using System;
using System.Collections.Generic;

namespace FitSocial.Domain.Entities;

/// <summary>
/// Domain projection representing a coach item for the discover coach list.
/// </summary>
public class CoachListSummary
{
    public Guid CoachId { get; set; }
    public string? FullName { get; set; }
    public string? AvatarUrl { get; set; }
    public int? ExperienceYears { get; set; }
    public string? Bio { get; set; }
    public string? CertificateUrl { get; set; }
    public string? Status { get; set; }
    public string? ApprovalStatus { get; set; }
    public double AverageRating { get; set; }
    public int TotalReviews { get; set; }
    public List<string> Locations { get; set; } = new();
}
