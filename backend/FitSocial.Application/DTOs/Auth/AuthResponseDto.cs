namespace FitSocial.Application.DTOs.Auth;

public class AuthResponseDto
{
    public string AccessToken { get; set; } = string.Empty;

    public string RefreshToken { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }

    public UserDto User { get; set; } = new();

    public bool IsBlockedDueToReports { get; set; }

    public string? BlockReasonMessage { get; set; }

    public string? AppealToken { get; set; }

    public int? WarningCount { get; set; }

    /// <summary>
    /// Indicates that the 3-day appeal window for a locked account has expired.
    /// </summary>
    public bool IsAppealWindowExpired { get; set; }

    /// <summary>
    /// UTC deadline until which a locked account can submit an appeal (3 days from lock time).
    /// </summary>
    public DateTime? AppealDeadlineUtc { get; set; }

    /// <summary>
    /// Indicates that the coach account is locked because the activation payment has not been completed yet.
    /// </summary>
    public bool IsPaymentPending { get; set; }
}
