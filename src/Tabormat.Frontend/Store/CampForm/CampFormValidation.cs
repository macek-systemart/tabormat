using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.CampForm;

/// <summary>
/// The field rules of the camp form, step by step, as messages keyed by the same field names the form reads its errors
/// by (and <see cref="CampFormServerErrors"/> maps the server's errors to). The pages decide when a step is checked.
/// </summary>
public static class CampFormValidation
{
    /// <param name="form">The form values.</param>
    /// <param name="step">The wizard step (<see cref="CampFormStep"/>) to check.</param>
    /// <param name="startMustBeAfter">
    /// A new camp must start after this day (today); <c>null</c> when editing, where the start date is only required.
    /// </param>
    /// <param name="nowUtc">The current instant: a new or changed registration schedule must be in the future.</param>
    public static Dictionary<string, string> ValidateStep(CampFormState form, int step, DateOnly? startMustBeAfter, DateTime nowUtc)
    {
        var errors = new Dictionary<string, string>();
        var label = EventTypeLabelService.GetName(form.EventType, CzechCase.Genitive);

        switch (step)
        {
            case CampFormStep.BasicInfo:
                if (string.IsNullOrWhiteSpace(form.Name))
                    errors["Name"] = $"Název {label} je povinný";
                else if (form.Name.Length < 2)
                    errors["Name"] = $"Název {label} musí mít alespoň 2 znaky";
                else if (form.Name.Length > 120)
                    errors["Name"] = $"Název {label} smí mít nejvýše 120 znaků";

                if (form.Description?.Length > 2000)
                    errors["Description"] = "Popis smí mít nejvýše 2000 znaků";

                if (!string.IsNullOrWhiteSpace(form.WebsiteUrl))
                {
                    if (!Uri.TryCreate(form.WebsiteUrl, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != "http" && uri.Scheme != "https"))
                        errors["WebsiteUrl"] = "URL webu musí být platná URL adresa";
                    else if (form.WebsiteUrl.Length > 500)
                        errors["WebsiteUrl"] = "URL webu smí mít nejvýše 500 znaků";
                }
                break;

            case CampFormStep.Dates:
                if (!form.StartDate.HasValue)
                    errors["StartDate"] = "Datum zahájení je povinné";
                else if (startMustBeAfter.HasValue && form.StartDate.Value <= startMustBeAfter.Value)
                    errors["StartDate"] = "Datum zahájení musí být v budoucnosti";

                if (!form.EndDate.HasValue)
                    errors["EndDate"] = "Datum ukončení je povinné";
                // A one-day event ends on the day it starts (D-051).
                else if (form.StartDate.HasValue && form.EndDate.Value < form.StartDate.Value)
                    errors["EndDate"] = "Datum ukončení nesmí být před datem zahájení";

                if (string.IsNullOrWhiteSpace(form.Location))
                    errors["Location"] = "Místo konání je povinné";
                else if (form.Location.Length > 120)
                    errors["Location"] = "Místo konání smí mít nejvýše 120 znaků";

                // The registration schedule (B-014): the rules of the API, the event ending with its last Prague day.
                var eventEndsBefore = form.EndDate is { } endDate ? PragueTime.StartOfDayUtc(endDate.AddDays(1)) : (DateTime?)null;
                foreach (var (field, message) in RegistrationScheduleRules.Check(
                             form.RegistrationOpenFrom, form.RegistrationOpenTo, eventEndsBefore, nowUtc,
                             form.LoadedRegistrationOpenFrom, form.LoadedRegistrationOpenTo))
                {
                    errors.TryAdd(field, message);
                }
                break;

            case CampFormStep.Audience:
                if (!form.Capacity.HasValue || form.Capacity.Value < 1)
                    errors["Capacity"] = "Kapacita je povinná a musí být alespoň 1";

                if (form.MinAge.HasValue && form.MaxAge.HasValue && form.MinAge.Value > form.MaxAge.Value)
                    errors["MinAge"] = "Minimální věk nesmí být vyšší než maximální věk";

                if (form.AllowWaitlist && !WaitlistRules.IsValidOfferDays(form.WaitlistOfferDays))
                    errors["WaitlistOfferDays"] = $"Platnost nabídky místa musí být {WaitlistRules.MinOfferDays} až {WaitlistRules.MaxOfferDays} dní";
                break;

            case CampFormStep.Application:
                if (form.TermsMode != ApplicationFieldMode.Hidden && string.IsNullOrWhiteSpace(form.TermsText))
                    errors["TermsText"] = "Text podmínek je povinný, pokud jsou podmínky zapnuté";
                else if (form.TermsText?.Length > 10000)
                    errors["TermsText"] = "Text podmínek smí mít nejvýše 10 000 znaků";
                break;

            case CampFormStep.Pricing:
                // 0 Kč is a valid price: a free event (the API accepts it, D-045).
                if (!form.Price.HasValue)
                    errors["Price"] = "Cena je povinná (u akce zdarma zadejte 0)";
                else if (form.Price.Value < 0)
                    errors["Price"] = "Cena nesmí být záporná";

                break;
        }

        return errors;
    }
}
