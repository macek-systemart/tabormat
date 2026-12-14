using Tabormat.Application.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>What the wizard holds between sending the code and entering it: limits of sending, tries, expiry and a code that works once.</summary>
[TestFixture]
public class SetupPendingStoreTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
    private static readonly byte[] Code = [1, 2, 3, 4];
    private static readonly byte[] Other = [4, 3, 2, 1];

    private static SetupPending Pending(string email = "majitel@example.test", byte[]? code = null, DateTime? expiresAt = null) => new()
    {
        Email = email,
        PasswordHash = "hash",
        OrganizationName = "Orlíci",
        SmtpHost = "smtp.example.test",
        SmtpPort = 587,
        SmtpSecurity = OwnSmtpSecurity.StartTls,
        FromEmail = "tabor@example.test",
        CodeHash = code ?? Code,
        ExpiresAt = expiresAt ?? Now + SetupPendingStore.CodeLifetime
    };

    [Test]
    public void RightCode_ReturnsTheSetup_AndWorksOnce()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending());

        var first = store.TakeIfCodeMatches("majitel@example.test", Code, Now);
        var second = store.TakeIfCodeMatches("majitel@example.test", Code, Now);

        Assert.Multiple(() =>
        {
            Assert.That(first.Result, Is.EqualTo(SetupCodeCheck.Matches));
            Assert.That(first.Pending!.OrganizationName, Is.EqualTo("Orlíci"));
            Assert.That(second.Result, Is.EqualTo(SetupCodeCheck.NoCode));
        });
    }

    // An instance that the tests keep open sets up many owners: the address that is set up gives its sends back, so the limit of distinct
    // addresses does not run out of a series of setups.
    [Test]
    public void RightCode_GivesTheSendsOfTheAddressBack()
    {
        var store = new SetupPendingStore();
        for (var i = 0; i < SetupPendingStore.MaxEntries; i++)
        {
            Assert.That(store.TryRegisterSend($"majitel{i}@example.test", Now), Is.True);
        }

        Assert.That(store.TryRegisterSend("dalsi@example.test", Now), Is.False, "the store of open setups is full");

        store.Put("majitel0@example.test", Pending("majitel0@example.test"));
        Assert.That(store.TakeIfCodeMatches("majitel0@example.test", Code, Now).Result, Is.EqualTo(SetupCodeCheck.Matches));

        Assert.That(store.TryRegisterSend("dalsi@example.test", Now), Is.True, "a place is free again");
    }

    [Test]
    public void UnknownEmail_HasNoCode()
    {
        Assert.That(new SetupPendingStore().TakeIfCodeMatches("nikdo@example.test", Code, Now).Result, Is.EqualTo(SetupCodeCheck.NoCode));
    }

    [Test]
    public void CodeThatIsPastItsLifetime_IsGone()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending(expiresAt: Now.AddMinutes(15)));

        var result = store.TakeIfCodeMatches("majitel@example.test", Code, Now.AddMinutes(15));

        Assert.That(result.Result, Is.EqualTo(SetupCodeCheck.NoCode));
    }

    [Test]
    public void WrongCodes_AreCounted_AndTheFifthUsesTheCodeUp_EvenForTheRightOneAfterwards()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending());

        var results = Enumerable.Range(0, SetupPendingStore.MaxAttempts)
            .Select(_ => store.TakeIfCodeMatches("majitel@example.test", Other, Now).Result).ToList();
        var right = store.TakeIfCodeMatches("majitel@example.test", Code, Now);

        Assert.Multiple(() =>
        {
            Assert.That(results.Take(SetupPendingStore.MaxAttempts - 1), Is.All.EqualTo(SetupCodeCheck.Wrong));
            Assert.That(results.Last(), Is.EqualTo(SetupCodeCheck.TooManyAttempts));
            Assert.That(right.Result, Is.EqualTo(SetupCodeCheck.NoCode), "a new code has to be sent");
        });
    }

    [Test]
    public void ARightCodeAmongWrongOnes_StillWorks()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending());
        for (var i = 0; i < SetupPendingStore.MaxAttempts - 1; i++)
        {
            store.TakeIfCodeMatches("majitel@example.test", Other, Now);
        }

        Assert.That(store.TakeIfCodeMatches("majitel@example.test", Code, Now).Result, Is.EqualTo(SetupCodeCheck.Matches));
    }

    [Test]
    public void ACodeThatCannotBeSigned_NeverMatches()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending());

        Assert.That(store.TakeIfCodeMatches("majitel@example.test", null, Now).Result, Is.EqualTo(SetupCodeCheck.Wrong));
    }

    [Test]
    public void ANewCodeForTheSameEmail_ReplacesTheOldOne()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending(code: Code));
        store.Put("majitel@example.test", Pending(code: Other));

        Assert.Multiple(() =>
        {
            Assert.That(store.TakeIfCodeMatches("majitel@example.test", Code, Now).Result, Is.EqualTo(SetupCodeCheck.Wrong));
            Assert.That(store.TakeIfCodeMatches("majitel@example.test", Other, Now).Result, Is.EqualTo(SetupCodeCheck.Matches));
        });
    }

    [Test]
    public void SendsPerEmail_AreLimitedPerHour()
    {
        var store = new SetupPendingStore();

        var results = Enumerable.Range(0, SetupPendingStore.MaxSendsPerWindow + 1)
            .Select(_ => store.TryRegisterSend("majitel@example.test", Now)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(results.Take(SetupPendingStore.MaxSendsPerWindow), Is.All.True);
            Assert.That(results.Last(), Is.False);
            Assert.That(store.TryRegisterSend("jiny@example.test", Now), Is.True, "another e-mail has its own budget");
            Assert.That(store.TryRegisterSend("majitel@example.test", Now + SetupPendingStore.SendWindow), Is.True, "an hour later");
        });
    }

    [Test]
    public void TooManyOpenSetups_AreRefused()
    {
        var store = new SetupPendingStore();
        for (var i = 0; i < SetupPendingStore.MaxEntries; i++)
        {
            Assert.That(store.TryRegisterSend($"majitel{i}@example.test", Now), Is.True);
        }

        Assert.That(store.TryRegisterSend("dalsi@example.test", Now), Is.False);
    }

    [Test]
    public void Clear_ForgetsEverything()
    {
        var store = new SetupPendingStore();
        store.Put("majitel@example.test", Pending());
        for (var i = 0; i < SetupPendingStore.MaxSendsPerWindow; i++)
        {
            store.TryRegisterSend("majitel@example.test", Now);
        }

        store.Clear();

        Assert.Multiple(() =>
        {
            Assert.That(store.TakeIfCodeMatches("majitel@example.test", Code, Now).Result, Is.EqualTo(SetupCodeCheck.NoCode));
            Assert.That(store.TryRegisterSend("majitel@example.test", Now), Is.True);
        });
    }
}
