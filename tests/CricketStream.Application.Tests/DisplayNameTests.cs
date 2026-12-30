using CricketStream.Infrastructure.Identity;
using Xunit;

namespace CricketStream.Application.Tests;

public class DisplayNameTests
{
    [Theory]
    [InlineData("gnana.nikhil@example.com", "Gnana Nikhil")]
    [InlineData("SCORER_one-two@x.io", "Scorer One Two")]
    [InlineData("admin@cricketstream.com", "Admin")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void The_greeting_name_is_made_from_the_email_when_none_is_saved(string? email, string expected)
        => Assert.Equal(expected, AuthService.NameFromEmail(email));
}
