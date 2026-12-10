using FitSocial.Domain.Constants;
using FitSocial.Domain.Entities;
using FitSocial.Domain.Interfaces;
using FitSocial.Domain.Policies;
using FitSocial.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FitSocial.Infrastructure.Repositories
{
    public class TrainingPackageRepository : Repository<TrainingPackage>, ITrainingPackageRepository
    {
        private static readonly string[] PaidPurchasedStatuses =
        {
            PaymentConstants.OrderStatusPaid,
            PaymentConstants.OrderStatusActive,
            PaymentConstants.OrderStatusCompleted,
            PaymentConstants.OrderStatusRefundPending,
            PaymentConstants.OrderStatusRefunded
        };

        public TrainingPackageRepository(FitSocialDbContext dbContext) : base(dbContext)
        {
        }

        public async Task<IEnumerable<TrainingPackage>> GetPackagesByCoachIdAsync(Guid coachId, CancellationToken cancellationToken = default)
        {
            return await DbSet
                .Include(x => x.Coach)
                    .ThenInclude(c => c.Coach)
                .Include(x => x.Media)
                .Where(x => x.CoachId == coachId)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        public override async Task<TrainingPackage?> GetByIdAsync(object id, CancellationToken cancellationToken = default)
        {
            return await DbSet
                .Include(x => x.Coach)
                    .ThenInclude(c => c.Coach)
                .Include(x => x.Coach)
                    .ThenInclude(c => c.CoachCertificates)
                .Include(x => x.Media)
                .FirstOrDefaultAsync(x => x.PackageId == (Guid)id, cancellationToken);
        }

        public async Task<IEnumerable<TrainingPackage>> GetAllActivePackagesAsync(
            string? searchKeyword = null,
            decimal? maxPrice = null,
            Guid? coachId = null,
            CancellationToken cancellationToken = default)
        {
            var query = DbSet
                .Include(x => x.Coach)
                    .ThenInclude(c => c.Coach)
                .Include(x => x.Media)
                .Where(x => x.IsActive == true);

            if (coachId.HasValue && coachId.Value != Guid.Empty)
            {
                query = query.Where(x => x.CoachId == coachId.Value);
            }

            if (maxPrice.HasValue && maxPrice.Value > 0)
            {
                query = query.Where(x => x.Price <= maxPrice.Value);
            }

            if (!string.IsNullOrWhiteSpace(searchKeyword))
            {
                var term = searchKeyword.Trim().ToLower();
                query = query.Where(x => (x.Title != null && x.Title.ToLower().Contains(term)) ||
                                         (x.Description != null && x.Description.ToLower().Contains(term)) ||
                                         (x.TargetAudience != null && x.TargetAudience.ToLower().Contains(term)) ||
                                         (x.Coach != null && x.Coach.Coach != null && x.Coach.Coach.FullName != null && x.Coach.Coach.FullName.ToLower().Contains(term)));
            }

            return await query
                .OrderByDescending(x => x.CreatedAt)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        public Task<(List<OrderDetail> Items, int TotalCount)> GetPurchasedOrderDetailsAsync(
            Guid traineeId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            return GetPurchasedOrderDetailsAsync(
                traineeId,
                pageNumber,
                pageSize,
                searchKeyword: null,
                packageType: null,
                status: null,
                sortBy: null,
                cancellationToken: cancellationToken);
        }

        private static IQueryable<OrderDetail> IncludeFullPurchasedDetails(IQueryable<OrderDetail> query, Guid traineeId) =>
            query
                .Include(od => od.Order)
                    .ThenInclude(o => o.RefundRequests)
                .Include(od => od.Package)
                    .ThenInclude(p => p!.Coach)
                        .ThenInclude(c => c.Coach)
                .Include(od => od.Package)
                    .ThenInclude(p => p!.Media)
                .Include(od => od.Package)
                    .ThenInclude(p => p!.Reviews.Where(r => r.TraineeId == traineeId))
                        .ThenInclude(r => r.ReviewMedia)
                .Include(od => od.TrainingPlans)
                .Include(od => od.MealPlans);

        public async Task<(List<OrderDetail> Items, int TotalCount)> GetPurchasedOrderDetailsAsync(
            Guid traineeId,
            int pageNumber,
            int pageSize,
            string? searchKeyword,
            string? packageType = null,
            string? status = null,
            string? sortBy = null,
            CancellationToken cancellationToken = default)
        {
            if (pageNumber < 1) pageNumber = 1;
            if (pageSize < 1) pageSize = 10;

            var baseQuery = DbContext.Set<OrderDetail>()
                .Where(od => od.PackageId != null
                             && od.Package != null
                             && od.Order.BuyerId == traineeId
                             && (od.Order.OrderType == null || od.Order.OrderType.ToUpper() == PaymentConstants.OrderTypePackage)
                             && od.Order.OrderStatus != null
                             && PaidPurchasedStatuses.Contains(od.Order.OrderStatus.ToUpper()));

            if (!string.IsNullOrWhiteSpace(searchKeyword))
            {
                var term = searchKeyword.Trim();
                if (term.Length > 200) term = term[..200];
                term = term.ToLower();

                baseQuery = baseQuery.Where(od =>
                    ((!string.IsNullOrEmpty(od.PackageTitle) ? od.PackageTitle : (od.Package != null ? od.Package.Title : null)) ?? string.Empty).ToLower().Contains(term) ||
                    ((!string.IsNullOrEmpty(od.CoachName) ? od.CoachName : (od.Package != null && od.Package.Coach != null && od.Package.Coach.Coach != null ? od.Package.Coach.Coach.FullName : null)) ?? string.Empty).ToLower().Contains(term));
            }

            if (!string.IsNullOrWhiteSpace(packageType) && !string.Equals(packageType.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
            {
                var normalizedType = packageType.Trim().ToUpperInvariant();
                baseQuery = baseQuery.Where(od =>
                    ((od.PackageType ?? (od.Package != null ? od.Package.PackageType : null) ?? "BOTH").ToUpper()) == normalizedType);
            }

            var hasStatusFilter = !string.IsNullOrWhiteSpace(status) && !string.Equals(status.Trim(), "ALL", StringComparison.OrdinalIgnoreCase);
            var normalizedSort = string.IsNullOrWhiteSpace(sortBy) ? "NEWEST" : sortBy.Trim().ToUpperInvariant();
            var requiresInMemoryEvaluation = hasStatusFilter || normalizedSort == "EXPIRING_SOON";

            if (!requiresInMemoryEvaluation)
            {
                var totalSqlCount = await baseQuery.CountAsync(cancellationToken);
                if (totalSqlCount == 0)
                {
                    return (new List<OrderDetail>(), 0);
                }

                var includedQuery = IncludeFullPurchasedDetails(baseQuery, traineeId);
                var orderedSql = normalizedSort switch
                {
                    "OLDEST" => includedQuery
                        .OrderBy(od => od.Order.CreatedAt ?? od.CreatedAt ?? DateTime.MinValue)
                        .ThenBy(od => od.OrderDetailsId),
                    "PRICE_DESC" => includedQuery
                        .OrderByDescending(od => od.PackagePrice ?? (od.Package != null ? od.Package.Price : 0m))
                        .ThenByDescending(od => od.CreatedAt)
                        .ThenByDescending(od => od.OrderDetailsId),
                    "PRICE_ASC" => includedQuery
                        .OrderBy(od => od.PackagePrice ?? (od.Package != null ? od.Package.Price : 0m))
                        .ThenByDescending(od => od.CreatedAt)
                        .ThenByDescending(od => od.OrderDetailsId),
                    _ => includedQuery
                        .OrderByDescending(od => od.Order.CreatedAt ?? od.CreatedAt ?? DateTime.MinValue)
                        .ThenByDescending(od => od.OrderDetailsId)
                };

                var pagedItems = await orderedSql
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .AsNoTracking()
                    .AsSplitQuery()
                    .ToListAsync(cancellationToken);

                return (pagedItems, totalSqlCount);
            }

            // Step A: Lightweight projection for status/expiry evaluation without loading media, reviews, or coach details.
            var lightweightRows = await baseQuery
                .Select(od => new
                {
                    od.OrderDetailsId,
                    od.CreatedAt,
                    od.PackageDurationDays,
                    od.PackagePrice,
                    od.PackageType,
                    OrderCreatedAt = od.Order.CreatedAt,
                    OrderStatus = od.Order.OrderStatus,
                    PackageDuration = od.Package!.DurationDays,
                    PkgPrice = od.Package!.Price,
                    PkgType = od.Package!.PackageType,
                    RefundRequests = od.Order.RefundRequests
                        .Select(r => new { r.Status, r.StaffNote, r.RequestedAt, r.CreatedAt })
                        .ToList(),
                    TrainingPlans = od.TrainingPlans
                        .Select(p => new { p.TrainingPlanId, p.Status, p.CreatedAt })
                        .ToList(),
                    MealPlans = od.MealPlans
                        .Select(m => new { m.MealPlanId, m.Status, m.CreatedAt })
                        .ToList()
                })
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync(cancellationToken);

            // Step B: Resolve enrollment state via shared policy, filter, sort, and slice paged IDs.
            var nowUtc = DateTime.UtcNow;
            var evaluated = lightweightRows
                .Select(item =>
                {
                    var shell = new OrderDetail
                    {
                        OrderDetailsId = item.OrderDetailsId,
                        CreatedAt = item.CreatedAt,
                        PackageDurationDays = item.PackageDurationDays,
                        PackagePrice = item.PackagePrice,
                        PackageType = item.PackageType,
                        Order = new Order
                        {
                            CreatedAt = item.OrderCreatedAt,
                            OrderStatus = item.OrderStatus,
                            RefundRequests = item.RefundRequests
                                .Select(r => new RefundRequest
                                {
                                    Status = r.Status,
                                    StaffNote = r.StaffNote,
                                    RequestedAt = r.RequestedAt,
                                    CreatedAt = r.CreatedAt
                                })
                                .ToList()
                        },
                        Package = new TrainingPackage
                        {
                            DurationDays = item.PackageDuration,
                            Price = item.PkgPrice,
                            PackageType = item.PkgType
                        },
                        TrainingPlans = item.TrainingPlans
                            .Select(p => new TrainingPlan
                            {
                                TrainingPlanId = p.TrainingPlanId,
                                Status = p.Status,
                                CreatedAt = p.CreatedAt
                            })
                            .ToList(),
                        MealPlans = item.MealPlans
                            .Select(m => new MealPlan
                            {
                                MealPlanId = m.MealPlanId,
                                Status = m.Status,
                                CreatedAt = m.CreatedAt
                            })
                            .ToList()
                    };

                    return new
                    {
                        item.OrderDetailsId,
                        Shell = shell,
                        State = PurchasedPackageEnrollmentPolicy.Resolve(shell, nowUtc)
                    };
                });

            if (hasStatusFilter)
            {
                var normalizedStatus = status!.Trim().ToUpperInvariant();
                evaluated = evaluated.Where(x => string.Equals(x.State.EnrollmentStatus, normalizedStatus, StringComparison.OrdinalIgnoreCase));
            }

            evaluated = normalizedSort switch
            {
                "OLDEST" => evaluated
                    .OrderBy(x => x.Shell.Order?.CreatedAt ?? x.Shell.CreatedAt ?? DateTime.MinValue)
                    .ThenBy(x => x.OrderDetailsId),
                "EXPIRING_SOON" => evaluated
                    .OrderBy(x => x.State.EnrollmentStatus == "ACTIVE" ? 0 : 1)
                    .ThenBy(x => x.State.ExpiresAt ?? DateTime.MaxValue)
                    .ThenByDescending(x => x.OrderDetailsId),
                "PRICE_DESC" => evaluated
                    .OrderByDescending(x => x.Shell.PackagePrice ?? x.Shell.Package?.Price ?? 0m)
                    .ThenByDescending(x => x.Shell.CreatedAt)
                    .ThenByDescending(x => x.OrderDetailsId),
                "PRICE_ASC" => evaluated
                    .OrderBy(x => x.Shell.PackagePrice ?? x.Shell.Package?.Price ?? 0m)
                    .ThenByDescending(x => x.Shell.CreatedAt)
                    .ThenByDescending(x => x.OrderDetailsId),
                _ => evaluated
                    .OrderByDescending(x => x.Shell.Order?.CreatedAt ?? x.Shell.CreatedAt ?? DateTime.MinValue)
                    .ThenByDescending(x => x.OrderDetailsId)
            };

            var rankedIds = evaluated.Select(x => x.OrderDetailsId).ToList();
            var totalCount = rankedIds.Count;
            var pagedIds = rankedIds
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            if (pagedIds.Count == 0)
            {
                return (new List<OrderDetail>(), totalCount);
            }

            // Step C: Fetch full entity graphs ONLY for the current page and preserve evaluated sort order.
            var loaded = await IncludeFullPurchasedDetails(
                    DbContext.Set<OrderDetail>().Where(od => pagedIds.Contains(od.OrderDetailsId)),
                    traineeId)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync(cancellationToken);

            var byId = loaded.ToDictionary(od => od.OrderDetailsId);
            var orderedItems = pagedIds
                .Where(id => byId.ContainsKey(id))
                .Select(id => byId[id])
                .ToList();

            return (orderedItems, totalCount);
        }
    }
}
