using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>Sets the information for parents of an event (D-123); an empty text removes it.</summary>
public class UpdateCampParentInfoRequest
{
    /// <summary>The HTML of the editor (the server cleans it); at most <see cref="CampParentInfo.MaxLength"/> characters before and after the cleaning.</summary>
    [MaxLength(CampParentInfo.MaxLength)]
    public string? Html { get; set; }
}
