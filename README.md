# Cricket Broadcast Stream — API

[![CI](https://github.com/hemanth-vadala-1617/CricketBroadcast_Backend/actions/workflows/ci.yml/badge.svg)](https://github.com/hemanth-vadala-1617/CricketBroadcast_Backend/actions/workflows/ci.yml)

Manual cricket scoring + TV-graphics backend. A scorer enters every ball; the server computes the whole match state and pushes it in real time to the OBS overlay, the producer console and the public page.

Video/audio is **not** handled here. Stream with OBS (overlay page as a Browser Source + your own mic/video) to YouTube/Facebook. Ball-by-ball text commentary was removed on purpose (it is spoken in OBS).

## Stack
.NET 9 · ASP.NET Core · EF Core 9 + SQLite (snake_case) · ASP.NET Identity + JWT · SignalR · FluentValidation · Serilog

```
src/
  CricketStream.Domain          entities, enums, pure cricket rules (CricketRules) — no EF, no HTTP
  CricketStream.Contracts       request/response DTOs (MatchStateDto is the one realtime payload)
  CricketStream.Application     services, MatchStateBuilder (projection), BallEngine, validators, Result<T>
  CricketStream.Infrastructure  EF Core DbContext, migrations, Identity/JWT, seeder
  CricketStream.API             controllers, SignalR hub, Program.cs
tests/
  CricketStream.Domain.Tests        rule tests (extras, free hit, strike, targets, overs-left-today)
  CricketStream.Application.Tests   full match replays through the real services (in-memory EF)
```

## Run it
Nothing to install: the database is a SQLite file the app creates itself.
```powershell
dotnet run --project src/CricketStream.API        # http://localhost:5141
dotnet test CricketStream.slnx
```
On every start the API creates `src/CricketStream.API/App_Data/cricket.db` (git-ignored), applies any new migrations, and seeds the roles, the admin user, the rule presets (T20, BBL, T10, ODI, Test 5-day), a default overlay theme and, because `Seed:SampleData` is on in Development, an India vs Australia sample (2 squads, 1 tournament, 1 venue). Each clone gets its own database. To start fresh, stop the API and delete `App_Data`.

* **Admin login**: set `Seed:AdminEmail` and `Seed:AdminPassword` yourself before the first start (user-secrets, or the environment variables `Seed__AdminEmail` and `Seed__AdminPassword`). The password needs at least 8 characters with an upper-case letter, a lower-case letter and a digit. The admin is created only when it does not exist yet, so changing `Seed:AdminPassword` later needs a fresh database or a password reset.
* **JWT secret**: generated on first start and kept in `App_Data/jwt.secret`. Set `JwtSettings:Secret` (user-secrets or an environment variable) to use your own.
* **Database location**: set `ConnectionStrings:DefaultConnection` (for example `Data Source=D:\data\cricket.db`) or `Data:Path` to move the data folder. `Database:AutoMigrate` (default `true`) turns the automatic migration off.
* Production: leave `Seed:SampleData` off, set your own `Seed:AdminPassword` before the first start, and back up the `App_Data` folder.

## Design rules that matter
* **The ball log is the source of truth.** Totals, batter/bowler figures, partnerships, fall of wickets, timeline and the whole `MatchStateDto` are recomputed from the non-voided balls by `MatchStateBuilder`. Undo *voids* a ball and rewinds the crease to the exact pre-ball positions stored on that ball.
* **The server decides.** The scorer sends runs/extras/wicket only — never who is on strike or bowling. Free hit, wide/no-ball rules, bowler eligibility (no consecutive overs, max overs), dismissal validity and match results are all enforced in `Domain/Application`.
* **One realtime message**: `MatchStateUpdated(MatchStateDto)` with a monotonically increasing `version` (also the optimistic-concurrency token — a second scorer gets **409**, not corruption). The hub is read-only; every mutation is an authorised REST call. `JoinMatch(matchId)` replies with the current state, which doubles as the resync after a reconnect.
* **Idempotent scoring**: every ball carries a `clientRequestId` (unique index); a retried request returns the current state instead of a second ball.
* **No exceptions for expected failures**: services return `Result<T>`; controllers map them to 400/404/409/422 ProblemDetails.
* `DateTimeOffset` values are stored as UTC ticks (SQLite cannot sort or compare them otherwise).

## API at a glance
| Area | Endpoints |
|---|---|
| Auth | `POST /api/auth/login` · `/refresh` · `/logout` · `GET /api/auth/me` |
| Master data (admin writes) | `/api/teams` · `/api/players` · `/api/venues` · `/api/tournaments` · `/api/match-rules` · `/api/themes` · `POST /api/media` (image upload) |
| Match lifecycle | `/api/matches` (CRUD) · `PUT {id}/squad` · `POST {id}/toss` · `/start` · `/innings/start` · `/innings/end` · `/complete` · `/pause` · `/resume` · `/clock/advance` · `PUT /clock/overs-lost` · `PUT /win-probability` · `GET {id}/state` |
| Scoring | `POST /api/scoring/match/{id}/ball` · `/new-batter` · `/new-bowler` · `/swap-strike` · `/retire` · `/penalty` |
| Corrections | `POST /api/revisions/match/{id}/undo` · `PUT …/last-ball` (edit) · `POST …/cancel-innings` |
| Overlay | `PUT /api/graphics/match/{id}/{key}` with `{isVisible, payload}` — see *Overlay graphics* below |
| Public (anonymous, rate-limited) | `GET /api/public/matches?status=live` · `GET /api/public/matches/{id}/state` |
| Realtime | SignalR `/hubs/match` — `JoinMatch(guid)` / `LeaveMatch(guid)`; server → client `MatchStateUpdated` |

## Overlay graphics
Each graphic is a row of `{isVisible, payload}` keyed by name; `MatchStateBuilder.GraphicKeys` is the list the server accepts, and the payload of a visible graphic is validated (`AudienceGraphics`). An unknown key returns 422 — if the producer page reports "Unknown graphic", the running API is older than the page: restart it.

| Group | Keys |
|---|---|
| Core | `Scorebug` `BatterCards` `BowlerCard` `Timeline` `WinProbability` `FullScorecard` `Banner` |
| Broadcast | `TeamLineup` `Photo` `SessionSummary` `Disclaimer` `PitchReport` `Subscriber` `Alert` `CareerMilestone` |
| Audience | `SuperChat` `Poll` `ChatShoutout` `Sponsors` `SocialHandles` |
| Match data | `Partnership` `OverComparison` `WagonWheel` `PitchMap` `HeadToHead` `WinWorm` `ScorecardFow` `MatchSummary` |

The match state also carries the data these cards draw: `innings.matchups` (every batter against every bowler: runs, balls, dots, fours, sixes, outs, last 12 balls), shot and pitch placement for the wagon wheel and pitch map (`POST /api/scoring/match/{id}/placement`), per-over comparison, and `winEstimate` — a model-based chase percentage with its history by over (limited-overs second innings only; `WinEstimator`). The channel logo and watermark text are a channel-wide setting.

Roles: `SuperAdmin`, `Admin` (everything) · `Scorer` (toss/start/score/undo/clock/graphics) · `Producer` (graphics, win probability) · `Viewer`.

## Known limits (deliberate)
* One match scored at a time is the target; nothing breaks with more, but there is no per-match staff assignment.
* Undo walks back one ball at a time. To correct an older ball, undo back to it and re-score (this keeps strike/over state consistent by construction).
* DLS / revised targets and super overs are not modelled: enter the result by hand with `/complete`. The chase win percentage is an estimate from score, wickets and balls left; for other formats the producer sets win probability by hand.
* Uploaded images go to the local `uploads/` folder (override with `Uploads:Path`). Move to object storage if you deploy to several machines.
