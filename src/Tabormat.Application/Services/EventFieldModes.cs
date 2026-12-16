using Tabormat.Domain.Entities;
using Tabormat.Shared;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>Which built-in fields an event asks for, read from its stored settings: the one way from the entity to <see cref="ApplicationFieldModes"/>.</summary>
public static class EventFieldModes
{
    public static ApplicationFieldModes FieldModes(this Camp camp) => ApplicationFieldModes.Resolve(camp.FieldSettings, camp.RequireBirthNumber);

    /// <summary>The modes of the event of the application; the defaults when the event is not loaded.</summary>
    public static ApplicationFieldModes FieldModes(this CampApplication application) => application.Camp?.FieldModes() ?? ApplicationFieldModes.Resolve(null, requireBirthNumber: true);
}
