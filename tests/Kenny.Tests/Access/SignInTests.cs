using Kenny.Core.Access;
using Kenny.Tests.Jobs;

namespace Kenny.Tests.Access;

public sealed class SignInTests
{
    const string Client = "192.0.2.10";

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static JobHarness Harness(bool withGroup = true)
    {
        var harness = new JobHarness();
        var group = withGroup ? harness.Paperless.AddGroup("kenny-users").Id : 0;
        var other = harness.Paperless.AddGroup("Familie").Id;
        harness.Paperless.AddUser("erika", "richtig-123", other, group);
        harness.Paperless.AddUser("max", "auch-richtig", other);
        return harness;
    }

    [Fact]
    public async Task Member_of_the_sign_in_group_is_signed_in_with_id_and_display_name()
    {
        await using var harness = Harness();

        var result = await harness.SignIn.SignInAsync("erika", "richtig-123", Client, Ct);

        Assert.Equal(SignInOutcome.SignedIn, result.Outcome);
        Assert.Equal(harness.Paperless.Users[0].Id, result.User?.Id);
        Assert.Equal("erika", result.User?.Username);
        Assert.Equal("Erika Muster", result.User?.DisplayName);
    }

    [Fact]
    public async Task Password_is_checked_with_the_users_own_credentials_and_groups_with_the_service_token()
    {
        await using var harness = Harness();

        await harness.SignIn.SignInAsync("erika", "richtig-123", Client, Ct);

        Assert.Equal(["GET api/profile", "GET api/users", "GET api/groups"], harness.Paperless.Requests);
    }

    [Fact]
    public async Task Wrong_password_is_refused_without_looking_up_groups()
    {
        await using var harness = Harness();

        var result = await harness.SignIn.SignInAsync("erika", "falsch", Client, Ct);

        Assert.Equal(SignInOutcome.WrongCredentials, result.Outcome);
        Assert.Null(result.User);
        Assert.Equal(["GET api/profile"], harness.Paperless.Requests);
    }

    [Fact]
    public async Task Username_differing_in_case_is_refused_like_Paperless_does()
    {
        await using var harness = Harness();

        var result = await harness.SignIn.SignInAsync("Erika", "richtig-123", Client, Ct);

        Assert.Equal(SignInOutcome.WrongCredentials, result.Outcome);
    }

    [Fact]
    public async Task User_outside_the_sign_in_group_is_refused()
    {
        await using var harness = Harness();

        var result = await harness.SignIn.SignInAsync("max", "auch-richtig", Client, Ct);

        Assert.Equal(SignInOutcome.NotInGroup, result.Outcome);
        Assert.Null(result.User);
    }

    [Fact]
    public async Task Missing_sign_in_group_refuses_everyone()
    {
        await using var harness = Harness(withGroup: false);

        var result = await harness.SignIn.SignInAsync("erika", "richtig-123", Client, Ct);

        Assert.Equal(SignInOutcome.GroupMissing, result.Outcome);
    }

    [Fact]
    public async Task Service_token_without_permission_to_read_users_is_reported()
    {
        await using var harness = Harness();
        harness.Paperless.ServiceMayReadUsers = false;

        var result = await harness.SignIn.SignInAsync("erika", "richtig-123", Client, Ct);

        Assert.Equal(SignInOutcome.ServiceNotAllowed, result.Outcome);
    }

    [Fact]
    public async Task Empty_password_is_refused_without_asking_paperless()
    {
        await using var harness = Harness();

        var result = await harness.SignIn.SignInAsync("erika", "", Client, Ct);

        Assert.Equal(SignInOutcome.Incomplete, result.Outcome);
        Assert.Empty(harness.Paperless.Requests);
    }

    [Fact]
    public async Task Five_wrong_passwords_block_even_the_right_one()
    {
        await using var harness = Harness();
        for (var i = 0; i < SignInThrottle.UserLimit; i++)
            await harness.SignIn.SignInAsync("erika", "falsch", Client, Ct);
        harness.Paperless.Requests.Clear();

        var result = await harness.SignIn.SignInAsync("erika", "richtig-123", Client, Ct);

        Assert.Equal(SignInOutcome.TooManyAttempts, result.Outcome);
        Assert.Empty(harness.Paperless.Requests);
    }
}
