using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public sealed class RegistrationConfirmation
{
    public int NoticeVersion { get; set; }
    public int PolicyVersion { get; set; }
}

public sealed class UpdateRegistrationNoticeRequest
{
    public int ExpectedVersion { get; set; }

    [MaxLength(4000, ErrorMessage = "Text potvrzení může mít nejvýše 4 000 znaků.")]
    public string? Text { get; set; }
}
