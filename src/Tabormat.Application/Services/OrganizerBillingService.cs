using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

public class OrganizerBillingService : IOrganizerBillingService
{
    private readonly IOrganizerBillingRepository _billingRepository;
    private readonly IOrganizerRepository _organizerRepository;
    private readonly TimeProvider _timeProvider;

    public OrganizerBillingService(
        IOrganizerBillingRepository billingRepository,
        IOrganizerRepository organizerRepository,
        TimeProvider timeProvider)
    {
        _billingRepository = billingRepository;
        _organizerRepository = organizerRepository;
        _timeProvider = timeProvider;
    }

    public async Task<(BillingInfoResponse? Response, string? Error, int StatusCode)> UpdateBillingInfoAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        UpdateBillingInfoRequest request,
        CancellationToken cancellationToken = default)
    {
        // Check if organizer exists
        var organizer = await _organizerRepository.GetByIdWithUserAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Check if billing info already exists for this organizer
        var existingBilling = await _billingRepository.GetByOrganizerIdAsync(organizerId, cancellationToken);

        var validationError = BillingDetailsValidator.Validate(
            request.ICO, request.DIC, request.Country, request.IsVatPayer, existingBilling?.ICO, existingBilling?.DIC);
        if (validationError is not null)
        {
            return (null, validationError, 400);
        }

        if (existingBilling is not null)
        {
            // Update existing billing info
            existingBilling.BillingName = request.BillingName;
            existingBilling.ICO = BillingDetailsValidator.Normalize(request.ICO);
            existingBilling.DIC = BillingDetailsValidator.NormalizeDic(request.DIC);
            existingBilling.Street = request.Street;
            existingBilling.City = request.City;
            existingBilling.PostalCode = request.PostalCode;
            existingBilling.Country = request.Country;
            existingBilling.BankAccount = request.BankAccount;
            existingBilling.BankAccountIBAN = request.BankAccountIBAN;

            organizer.IsVatPayer = request.IsVatPayer;
            organizer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

            await _billingRepository.SaveChangesAsync(cancellationToken);

            return (BillingInfoMapping.ToResponse(existingBilling, organizer.IsVatPayer), null, 200);
        }
        else
        {
            // Create new billing info
            var billingInfo = new OrganizerBillingInfo
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizerId,
                BillingName = request.BillingName,
                ICO = BillingDetailsValidator.Normalize(request.ICO),
                DIC = BillingDetailsValidator.NormalizeDic(request.DIC),
                Street = request.Street,
                City = request.City,
                PostalCode = request.PostalCode,
                Country = request.Country,
                BankAccount = request.BankAccount,
                BankAccountIBAN = request.BankAccountIBAN
            };

            organizer.IsVatPayer = request.IsVatPayer;
            organizer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

            await _billingRepository.AddAsync(billingInfo, cancellationToken);
            await _billingRepository.SaveChangesAsync(cancellationToken);

            return (BillingInfoMapping.ToResponse(billingInfo, organizer.IsVatPayer), null, 200);
        }
    }
}
