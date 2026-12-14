using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>What a parent may change in an application at the moment (D-143).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApplicationEditMode>))]
public enum ApplicationEditMode
{
    /// <summary>A draft, or an application the organizer returned for completion: everything the wizard has.</summary>
    Full = 0,

    /// <summary>A sent application before the deadline: the contacts of the guardians, the questions the organizer marked, the transport and the handover.</summary>
    AfterSubmit = 1,

    /// <summary>Nothing: after the deadline, or in a status where the application no longer belongs to the parent. The core goes by "Požádat o opravu".</summary>
    Closed = 2
}
