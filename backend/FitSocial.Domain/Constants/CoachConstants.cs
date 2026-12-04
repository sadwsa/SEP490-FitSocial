namespace FitSocial.Domain.Constants;

public static class CoachConstants
{
    // ApprovalStatus
    public const string ApprovalStatusApproved = "APPROVED";
    public const string ApprovalStatusPending = "PENDING";
    public const string ApprovalStatusRejected = "REJECTED";

    // Status
    public const string StatusActive = "ACTIVE";
    public const string StatusInactive = "INACTIVE";
    public const string StatusSuspended = "SUSPENDED";

    /// <summary>
    /// A rejected coach application (either rejected by an admin or auto-rejected because all
    /// certificates were rejected / none were submitted) can be re-applied for with the same
    /// account, keeping the UserId and therefore payment and bank-account history.
    /// </summary>
    public static bool CanReregisterAfterRejection(string? approvalStatus)
        => string.Equals(approvalStatus, ApprovalStatusRejected, StringComparison.OrdinalIgnoreCase);
}
