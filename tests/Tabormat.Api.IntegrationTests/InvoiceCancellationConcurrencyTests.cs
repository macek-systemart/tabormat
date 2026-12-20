using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class InvoiceCancellationConcurrencyTests
{
    public sealed class InvoiceCheckGate
    {
        public TaskCompletionSource Checked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Armed { get; set; }
    }

    public class InvoiceRepositoryGate : DispatchProxy
    {
        private IInvoiceRepository _inner = null!;
        private InvoiceCheckGate _gate = null!;

        public static IInvoiceRepository Wrap(IInvoiceRepository inner, InvoiceCheckGate gate)
        {
            var proxy = Create<IInvoiceRepository, InvoiceRepositoryGate>();
            var wrapper = (InvoiceRepositoryGate)(object)proxy;
            wrapper._inner = inner;
            wrapper._gate = gate;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            try
            {
                var result = method!.Invoke(_inner, args);
                if (method.Name == nameof(IInvoiceRepository.GetByApplicationIdsAsync) && _gate.Armed)
                    return PauseAfterCheckAsync((Task<List<Invoice>>)result!);
                return result;
            }
            catch (TargetInvocationException ex)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
                throw;
            }
        }

        private async Task<List<Invoice>> PauseAfterCheckAsync(Task<List<Invoice>> query)
        {
            var invoices = await query;
            _gate.Checked.TrySetResult();
            await _gate.Continue.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return invoices;
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task LeaderCancellationAndOwnerIssuingCannotLeaveAnUnpaidInvoice(bool bulk, bool upload)
    {
        var gate = new InvoiceCheckGate();
        using var factory = new TabormatApiFactory(configureServices: services =>
        {
            services.RemoveAll<IInvoiceRepository>();
            services.AddScoped<IInvoiceRepository>(sp => InvoiceRepositoryGate.Wrap(ActivatorUtilities.CreateInstance<InvoiceRepository>(sp), gate));
        });
        var scenario = await factory.SeedInvoiceScenarioAsync();
        var leader = await factory.RegisterParentAsync();
        await factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == leader.UserId);
            user.Role = UserRole.Organizer;
            db.OrganizerMembers.Add(new OrganizerMember
            {
                UserId = user.Id, OrganizerId = scenario.Organizer.OrganizerId!.Value,
                Role = TeamRole.Leader, FullName = "Test Leader", IsActive = true
            });
            await db.SaveChangesAsync();
        });
        leader = await factory.LoginAsync(leader.Email, Sessions.Password);
        gate.Armed = true;

        var cancellation = bulk
            ? leader.Client.PostAsJsonAsync($"/api/camps/{scenario.CampId}/participants/bulk-status",
                new BulkStatusChangeRequest { ApplicationIds = [scenario.ApplicationId], NewStatus = ApplicationStatus.Cancelled })
            : leader.SetStatusResponseAsync(scenario.ApplicationId, ApplicationStatus.Cancelled);
        await gate.Checked.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            // An invoice payment's e-mail log checks its foreign key while holding the invoice row.
            await factory.WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Applications\" WHERE \"Id\" = {scenario.ApplicationId} FOR KEY SHARE NOWAIT"));
            var issuing = upload
                ? scenario.Organizer.UploadInvoiceAsync(scenario.ApplicationId, 2500)
                : scenario.Organizer.Client.PostAsJsonAsync($"/api/applications/{scenario.ApplicationId}/invoices/generate", new GenerateInvoiceRequest());
            await Task.WhenAny(issuing, Task.Delay(1500));
            gate.Continue.TrySetResult();
            var cancelled = await cancellation.WaitAsync(TimeSpan.FromSeconds(15));
            var issued = await issuing.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.That(cancelled.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancelled.Content.ReadAsStringAsync());
            Assert.That(issued.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await issued.Content.ReadAsStringAsync());
            var state = await factory.WithDbAsync(async db => new
            {
                Status = await db.Applications.Where(a => a.Id == scenario.ApplicationId).Select(a => a.Status).SingleAsync(),
                ActiveInvoices = await db.Invoices.CountAsync(i => i.ApplicationId == scenario.ApplicationId && i.Status != InvoiceStatus.Cancelled)
            });
            Assert.That(state.Status, Is.EqualTo(ApplicationStatus.Cancelled));
            Assert.That(state.ActiveInvoices, Is.Zero);
        }
        finally
        {
            gate.Continue.TrySetResult();
        }
    }
}
