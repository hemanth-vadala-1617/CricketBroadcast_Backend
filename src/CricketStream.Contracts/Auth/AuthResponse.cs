namespace CricketStream.Contracts.Auth;
public class AuthResponse {
    public string Token { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    /// <summary>The name to greet the person with ("Gnana Nikhil"): the saved name claim, else made from the e-mail ("gnana.nikhil@...").</summary>
    public string DisplayName { get; set; } = string.Empty;
    public IList<string> Roles { get; set; } = new List<string>();
}
