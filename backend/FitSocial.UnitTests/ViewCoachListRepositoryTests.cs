using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FitSocial.API.Controllers;
using FitSocial.Application.DTOs.Common;
using FitSocial.Application.Interfaces;
using FitSocial.Domain.Constants;
using FitSocial.Domain.Entities;
using FitSocial.Infrastructure.Data;
using FitSocial.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace FitSocial.UnitTests;

public class ViewCoachListRepositoryTests
{
    private static FitSocialDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FitSocialDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new FitSocialDbContext(options);
    }

    private static CoachProfile SeedCoach(
        FitSocialDbContext db,
        Guid coachId,
        string? fullName,
        string? roleCode = RoleConstants.Coach,
        bool? isLocked = false,
        string? approvalStatus = CoachConstants.ApprovalStatusApproved,
        string? status = CoachConstants.StatusActive,
        int? experienceYears = 3,
        string? bio = "Certified fitness coach",
        string? upgradeStatus = CoachConstants.StatusActive,
        DateTime? upgradeEndDay = null,
        bool createUpgrade = true,
        IEnumerable<int?>? ratings = null,
        IEnumerable<string>? locationNames = null)
    {
        var user = new User
        {
            UserId = coachId,
            Email = $"{coachId:N}@test.local",
            FullName = fullName,
            RoleCode = roleCode,
            IsLocked = isLocked,
            AvatarUrl = $"https://cdn.test/{coachId:N}.png"
        };
        db.Users.Add(user);

        var profile = new CoachProfile
        {
            CoachId = coachId,
            ExperienceYears = experienceYears,
            Bio = bio,
            ApprovalStatus = approvalStatus,
            Status = status,
            Coach = user
        };

        if (locationNames != null)
        {
            foreach (var locName in locationNames)
            {
                var loc = new Location { LocationId = Guid.NewGuid(), LocationName = locName };
                db.Locations.Add(loc);
                profile.Locations.Add(loc);
            }
        }

        db.CoachProfiles.Add(profile);

        if (createUpgrade)
        {
            db.CoachUpgrades.Add(new CoachUpgrade
            {
                UpgradeId = Guid.NewGuid(),
                CoachId = coachId,
                CoachSubscriptionPlansId = Guid.NewGuid(),
                OrderId = Guid.NewGuid(),
                Status = upgradeStatus,
                EndDay = upgradeEndDay,
                CreatedAt = DateTime.UtcNow
            });
        }

        if (ratings != null)
        {
            var traineeId = Guid.NewGuid();
            db.Users.Add(new User
            {
                UserId = traineeId,
                Email = $"trainee-{traineeId:N}@test.local",
                FullName = "Trainee",
                RoleCode = RoleConstants.Trainee
            });

            foreach (var r in ratings)
            {
                db.Reviews.Add(new Review
                {
                    ReviewId = Guid.NewGuid(),
                    CoachId = coachId,
                    TraineeId = traineeId,
                    Rating = r,
                    Comment = "Review comment"
                });
            }
        }

        return profile;
    }

    [Fact]
    public async Task GetAllCoachesWithDetailsAsync_FiltersEligibilityAndExpiredSubscriptions()
    {
        await using var db = CreateDbContext();
        var now = DateTime.UtcNow;

        var validFutureId = Guid.NewGuid();
        var validNoEndId = Guid.NewGuid();

        // Eligible coaches
        SeedCoach(db, validFutureId, "Active Future Coach", upgradeStatus: CoachConstants.StatusActive, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, validNoEndId, "Active Lifetime Coach", upgradeStatus: CoachConstants.StatusActive, upgradeEndDay: null);

        // Ineligible coaches
        SeedCoach(db, Guid.NewGuid(), "Locked Coach", isLocked: true, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Trainee Role", roleCode: RoleConstants.Trainee, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Pending Approval", approvalStatus: CoachConstants.ApprovalStatusPending, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Null Approval", approvalStatus: null, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Blocked Profile", status: "BLOCKED", upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Suspended Profile", status: CoachConstants.StatusSuspended, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Inactive Profile", status: CoachConstants.StatusInactive, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Null Status Profile", status: null, upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "No Subscription", createUpgrade: false);
        SeedCoach(db, Guid.NewGuid(), "Expired Status", upgradeStatus: "EXPIRED", upgradeEndDay: now.AddDays(10));
        SeedCoach(db, Guid.NewGuid(), "Expired EndDay", upgradeStatus: CoachConstants.StatusActive, upgradeEndDay: now.AddMinutes(-5));
        SeedCoach(db, Guid.NewGuid(), "Pending Upgrade", upgradeStatus: "PENDING", upgradeEndDay: now.AddDays(10));

        await db.SaveChangesAsync();

        var repo = new CoachProfileRepository(db);
        var (items, totalCount) = await repo.GetAllCoachesWithDetailsAsync(pageNumber: 1, pageSize: 20);

        Assert.Equal(2, totalCount);
        Assert.Equal(2, items.Count);
        Assert.Contains(items, c => c.CoachId == validFutureId);
        Assert.Contains(items, c => c.CoachId == validNoEndId);
    }

    [Fact]
    public async Task GetAllCoachesWithDetailsAsync_SearchAndMinExperienceAndProjections_WorkAccurately()
    {
        await using var db = CreateDbContext();
        var future = DateTime.UtcNow.AddDays(30);

        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();

        SeedCoach(db, aliceId, "Alice Yoga", experienceYears: 5, bio: "Specialist in Vinyasa",
            upgradeEndDay: future, ratings: new int?[] { 5, 4, null }, locationNames: new[] { "District 1", "District 3" });
        SeedCoach(db, bobId, "Bob Strength", experienceYears: 2, bio: "Powerlifting and strength",
            upgradeEndDay: future, ratings: new int?[] { 3 }, locationNames: new[] { "District 7" });

        await db.SaveChangesAsync();
        var repo = new CoachProfileRepository(db);

        // Case-insensitive search on Bio with trimming
        var (yogaItems, yogaTotal) = await repo.GetAllCoachesWithDetailsAsync(searchKeyword: "  VINYASA  ");
        Assert.Equal(1, yogaTotal);
        Assert.Single(yogaItems);
        Assert.Equal(aliceId, yogaItems[0].CoachId);
        Assert.Equal(4.5, yogaItems[0].AverageRating);
        Assert.Equal(2, yogaItems[0].TotalReviews);
        Assert.Equal(2, yogaItems[0].Locations.Count);

        // Search > 200 chars is truncated to 200 chars
        var longKeyword = new string('a', 200) + "extra";
        var (longItems, longTotal) = await repo.GetAllCoachesWithDetailsAsync(searchKeyword: longKeyword);
        Assert.Equal(0, longTotal);
        Assert.Empty(longItems);

        // minExperience positive vs non-positive
        var (expItems, expTotal) = await repo.GetAllCoachesWithDetailsAsync(minExperience: 4);
        Assert.Equal(1, expTotal);
        Assert.Equal("Alice Yoga", expItems[0].FullName);

        var (_, negTotal) = await repo.GetAllCoachesWithDetailsAsync(minExperience: -1);
        Assert.Equal(2, negTotal);
    }

    [Fact]
    public async Task GetAllCoachesWithDetailsAsync_SortingAndPagination_WorkAccurately()
    {
        await using var db = CreateDbContext();
        var future = DateTime.UtcNow.AddDays(30);

        SeedCoach(db, Guid.NewGuid(), "charlie", experienceYears: 8, upgradeEndDay: future, ratings: new int?[] { 3 });
        SeedCoach(db, Guid.NewGuid(), "Alice", experienceYears: 2, upgradeEndDay: future, ratings: new int?[] { 5, 5 });
        SeedCoach(db, Guid.NewGuid(), "bob", experienceYears: 5, upgradeEndDay: future, ratings: Array.Empty<int?>());

        await db.SaveChangesAsync();
        var repo = new CoachProfileRepository(db);

        // Default = exp_desc
        var (expDesc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: null);
        Assert.Equal(new[] { "charlie", "bob", "Alice" }, expDesc.Select(x => x.FullName).ToArray());

        // exp_asc
        var (expAsc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "exp_asc");
        Assert.Equal(new[] { "Alice", "bob", "charlie" }, expAsc.Select(x => x.FullName).ToArray());

        // name_asc (case-insensitive)
        var (nameAsc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "name_asc");
        Assert.Equal(new[] { "Alice", "bob", "charlie" }, nameAsc.Select(x => x.FullName).ToArray());

        // name_desc (case-insensitive)
        var (nameDesc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "name_desc");
        Assert.Equal(new[] { "charlie", "bob", "Alice" }, nameDesc.Select(x => x.FullName).ToArray());

        // rating_desc
        var (ratingDesc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "rating_desc");
        Assert.Equal(new[] { "Alice", "charlie", "bob" }, ratingDesc.Select(x => x.FullName).ToArray());

        // rating_asc
        var (ratingAsc, _) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "rating_asc");
        Assert.Equal(new[] { "bob", "charlie", "Alice" }, ratingAsc.Select(x => x.FullName).ToArray());

        // Pagination page 2, size 2
        var (page2, total) = await repo.GetAllCoachesWithDetailsAsync(sortBy: "name_asc", pageNumber: 2, pageSize: 2);
        Assert.Equal(3, total);
        Assert.Single(page2);
        Assert.Equal("charlie", page2[0].FullName);
    }

    [Fact]
    public void CoachesController_GetAllCoaches_EnforcesTraineeAndCoachRoles()
    {
        var method = typeof(CoachesController).GetMethod(nameof(CoachesController.GetAllCoaches));
        Assert.NotNull(method);

        var authorizeAttr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorizeAttr);
        Assert.Equal("TRAINEE,COACH", authorizeAttr!.Roles);
    }

    [Fact]
    public async Task CoachesController_GetAllCoaches_InvalidModelState_ReturnsBadRequest()
    {
        var mockService = new Mock<ICoachService>();
        var mockBankService = new Mock<ICoachBankAccountService>();
        var controller = new CoachesController(mockService.Object, mockBankService.Object);
        controller.ModelState.AddModelError("minExperience", "The value 'abc' is not valid for minExperience.");

        var actionResult = await controller.GetAllCoaches(null, null, null);

        var badRequest = Assert.IsType<BadRequestObjectResult>(actionResult);
        var payload = Assert.IsType<ApiResponseDto<object>>(badRequest.Value);
        Assert.False(payload.Success);
        Assert.Contains("not valid", payload.Message);
        mockService.Verify(s => s.GetAllCoachesAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
