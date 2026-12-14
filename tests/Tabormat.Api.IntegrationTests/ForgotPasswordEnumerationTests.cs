using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (security#12): forgot-password pro neexistující e-mail skončil po jednom dotazu, pro existující účet
// v rámci požadavku zapisoval token, renderoval šablonu a publikoval e-mail do fronty. Rozdíl v době odezvy
// prozradil, zda e-mail (rodič) Tábormat používá. Teď se žádost jen uloží (PasswordResetRequests) a zpracuje na
// pozadí, odpověď tedy nečeká na práci, která existenci účtu prozrazuje.
public class ForgotPasswordEnumerationTests
{
    [Test]
    public async Task ForgotPassword_ExistingAccount_RespondsWithoutWaitingForEmailPublishing()
    {
        var emailQueue = new BlockingEmailQueue();
        using var baseFactory = new TabormatApiFactory();
        // The account is registered (and its e-mail verified, D-059) through the ordinary host: the registration sends its
        // code within the request, which the blocking queue would hold. Both hosts share the database.
        var email = (await baseFactory.RegisterParentAsync()).Email;
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailQueueService>();
            services.AddSingleton<IEmailQueueService>(emailQueue);
        }));
        var client = factory.CreateClient();

        try
        {
            var response = await client
                .PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = email })
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            // E-mail se přesto odešle (na pozadí) — publikace teď čeká na uvolnění.
            var published = await emailQueue.PublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.That(published.To, Is.EqualTo(email));
        }
        finally
        {
            emailQueue.Release.TrySetResult();
        }
    }

    [Test]
    public async Task ForgotPassword_UnknownAndExistingAccount_ReturnSameResponse()
    {
        using var factory = new TabormatApiFactory();
        var parent = await factory.RegisterParentAsync();
        var client = factory.CreateClient();

        var existing = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest { Email = parent.Email });
        var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = Sessions.UniqueEmail("nobody") });

        Assert.That(existing.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await existing.Content.ReadAsStringAsync(), Is.EqualTo(await unknown.Content.ReadAsStringAsync()));
        await factory.EmailQueue.WaitForEmailAsync(parent.Email);
    }

    /// <summary>Fronta e-mailů, jejíž publikace čeká, dokud ji test neuvolní.</summary>
    private sealed class BlockingEmailQueue : IEmailQueueService
    {
        public TaskCompletionSource<EmailMessage> PublishStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            PublishStarted.TrySetResult(message);
            await Release.Task;
            return true;
        }
    }
}
