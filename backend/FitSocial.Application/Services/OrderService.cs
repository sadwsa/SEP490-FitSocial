using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FitSocial.Application.DTOs.Coach;
using FitSocial.Application.DTOs.Common;
using FitSocial.Application.DTOs.Orders;
using FitSocial.Application.Exceptions;
using FitSocial.Application.Interfaces;
using FitSocial.Domain.Constants;
using FitSocial.Domain.Entities;
using FitSocial.Domain.Interfaces;

namespace FitSocial.Application.Services;

public class OrderService : IOrderService
{
    private static readonly HashSet<string> CoachVisibleOrderStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        PaymentConstants.OrderStatusPaid,
        PaymentConstants.OrderStatusActive,
        PaymentConstants.OrderStatusCompleted,
        PaymentConstants.OrderStatusRefundPending,
        PaymentConstants.OrderStatusRefunded
    };
    private readonly IOrderRepository _orderRepository;
    private readonly ITrainingPackageRepository _packageRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;

    public OrderService(
        IOrderRepository orderRepository,
        ITrainingPackageRepository packageRepository,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork)
    {
        _orderRepository = orderRepository;
        _packageRepository = packageRepository;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<ApiResponseDto<OrderDto>> CreatePackageOrderAsync(
        Guid buyerId,
        CreatePackageOrderRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (buyerId == Guid.Empty)
        {
            throw new ValidationException("User is not authenticated.");
        }

        if (request == null || request.PackageId == Guid.Empty)
        {
            throw new ValidationException("Package ID is required.");
        }

        var buyer = await _userRepository.GetByIdAsync(buyerId, cancellationToken);
        if (buyer == null)
        {
            throw new NotFoundException("Buyer account not found.");
        }

        var package = await _packageRepository.GetByIdAsync(request.PackageId, cancellationToken);
        if (package == null)
        {
            throw new NotFoundException("Training package not found.");
        }

        if (package.IsActive != true)
        {
            throw new BusinessException("Training package is no longer available.");
        }

        if (package.CoachId == buyerId)
        {
            throw new BusinessException("You cannot purchase your own package.");
        }

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.NewGuid(),
            BuyerId = buyerId,
            CoachId = package.CoachId,
            TotalAmount = package.Price ?? 0,
            OrderStatus = "PENDING",
            OrderType = "PACKAGE",
            CreatedAt = now
        };

        var coachName = package.Coach?.Coach?.FullName;
        if (string.IsNullOrWhiteSpace(coachName))
        {
            var coachUser = await _userRepository.GetByIdAsync(package.CoachId, cancellationToken);
            coachName = coachUser?.FullName ?? coachUser?.Email ?? "Coach";
        }

        var orderDetail = new OrderDetail
        {
            OrderDetailsId = Guid.NewGuid(),
            OrderId = order.OrderId,
            PackageId = package.PackageId,
            PackagePrice = package.Price,
            PackageTitle = package.Title ?? "Training Package",
            PackageDurationDays = package.DurationDays,
            PackageType = package.PackageType ?? "BOTH",
            CoachName = coachName,
            CreatedAt = now
        };

        order.OrderDetails.Add(orderDetail);

        await _orderRepository.AddAsync(order, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var detailedOrder = await _orderRepository.GetOrderByIdWithDetailsAsync(order.OrderId, cancellationToken);
        return ApiResponseDto<OrderDto>.Ok(MapToOrderDto(detailedOrder ?? order), "Order created successfully.");
    }

    public async Task<ApiResponseDto<List<OrderDto>>> GetMyOrdersAsync(
        Guid buyerId,
        CancellationToken cancellationToken = default)
    {
        var orders = await _orderRepository.GetOrdersByBuyerIdAsync(buyerId, cancellationToken);
        var dtos = orders.Select(MapToOrderDto).ToList();
        return ApiResponseDto<List<OrderDto>>.Ok(dtos, "Orders retrieved successfully.");
    }

    public async Task<ApiResponseDto<OrderDto>> GetOrderByIdAsync(
        Guid orderId,
        Guid currentUserId,
        CancellationToken cancellationToken = default,
        bool isAdmin = false)
    {
        if (orderId == Guid.Empty)
        {
            throw new NotFoundException("Order not found.");
        }

        var order = await _orderRepository.GetOrderByIdWithDetailsAsync(orderId, cancellationToken);
        if (order == null)
        {
            throw new NotFoundException("Order not found.");
        }

        var isBuyer = currentUserId != Guid.Empty && order.BuyerId == currentUserId;
        var isOrderCoach = currentUserId != Guid.Empty && (
            order.CoachId == currentUserId
            || (order.OrderDetails != null && order.OrderDetails.Any(od => od.Package != null && od.Package.CoachId == currentUserId)));

        // Authorization: only the buyer, package coach, or admin can view the order
        if (!isAdmin && !isBuyer && !isOrderCoach)
        {
            throw new ForbiddenException("You do not have access to view this order.");
        }

        // Coach (when not buyer/admin) should only access orders that have completed payment (prevents PII/BuyerEmail leak on unpaid/cancelled draft orders)
        if (!isAdmin && !isBuyer && isOrderCoach)
        {
            var status = order.OrderStatus?.Trim();
            if (string.IsNullOrEmpty(status) || !CoachVisibleOrderStatuses.Contains(status))
            {
                throw new ForbiddenException("You do not have access to view this order.");
            }
        }

        return ApiResponseDto<OrderDto>.Ok(MapToOrderDto(order));
    }

    public async Task<ApiResponseDto<List<CoachTraineeGroupDto>>> GetCoachTraineeOrdersAsync(
        Guid coachId,
        CancellationToken cancellationToken = default)
    {
        if (coachId == Guid.Empty)
        {
            throw new ValidationException("Invalid coach identity.");
        }

        var orders = await _orderRepository.GetOrdersByCoachIdAsync(coachId, cancellationToken);

        var grouped = BuildTraineeGroups(orders, coachId);

        return ApiResponseDto<List<CoachTraineeGroupDto>>.Ok(grouped, "Trainee orders retrieved successfully.");
    }

    public async Task<ApiResponseDto<CoachTraineeGroupDto>> GetCoachTraineeOrderDetailAsync(
        Guid coachId,
        Guid traineeId,
        CancellationToken cancellationToken = default)
    {
        if (coachId == Guid.Empty)
        {
            throw new ValidationException("Invalid coach identity.");
        }

        if (traineeId == Guid.Empty)
        {
            throw new ValidationException("Invalid trainee identity.");
        }

        var orders = await _orderRepository.GetOrdersByCoachIdAsync(coachId, cancellationToken);

        var group = BuildTraineeGroups(orders, coachId)
            .FirstOrDefault(g => g.TraineeId == traineeId);

        if (group == null)
        {
            throw new NotFoundException("No trainee orders found for this trainee.");
        }

        return ApiResponseDto<CoachTraineeGroupDto>.Ok(group, "Trainee order details retrieved successfully.");
    }

    /// <summary>
    /// Gom đơn hàng của coach theo từng trainee và dựng DTO cho mỗi nhóm.
    /// Dùng chung cho API danh sách và API chi tiết một trainee để không lặp logic map.
    /// </summary>
    private static List<CoachTraineeGroupDto> BuildTraineeGroups(IEnumerable<Order> orders, Guid coachId)
    {
        return orders
            .GroupBy(o => o.BuyerId)
            .Select(group =>
            {
                var buyer = group.First().Buyer;
                var traineeName = buyer?.FullName ?? buyer?.Email ?? "Trainee";
                var traineeEmail = buyer?.Email ?? string.Empty;
                var traineePhone = buyer?.PhoneNumber;
                var traineeAvatar = buyer?.AvatarUrl;

                var today = DateTime.UtcNow.Date;
                var packages = new List<CoachTraineePackageOrderDto>();

                foreach (var order in group)
                {
                    var paymentCode = order.Payments?.FirstOrDefault()?.GatewayTransactionId;

                    foreach (var detail in order.OrderDetails)
                    {
                        var pkg = detail.Package;
                        if (pkg != null && pkg.CoachId != coachId && order.CoachId != coachId)
                        {
                            continue;
                        }

                        var plan = detail.TrainingPlans?.FirstOrDefault();
                        var mealPlan = detail.MealPlans?.FirstOrDefault();
                        var thumbnailUrl = pkg?.Media?.OrderBy(m => m.SortOrder).Select(m => m.MediaUrl).FirstOrDefault();

                        var pendingWorkoutReviews = plan?.TrainingPlanExercises?.Count(e =>
                            e.WorkoutCompletionLogs?.Any(l =>
                                l.TraineeId == group.Key &&
                                string.Equals(l.Status, "PENDING_REVIEW", StringComparison.OrdinalIgnoreCase)) == true) ?? 0;

                        var pendingMealReviews = mealPlan?.MealPlanItems?.Count(i =>
                            i.MealCompletionLogs?.Any(l =>
                                l.TraineeId == group.Key &&
                                string.Equals(l.Status, "PENDING_REVIEW", StringComparison.OrdinalIgnoreCase)) == true) ?? 0;

                        var pkgDto = new CoachTraineePackageOrderDto
                        {
                            OrderId = order.OrderId,
                            OrderDetailsId = detail.OrderDetailsId,
                            PackageId = detail.PackageId,
                            PackageTitle = detail.PackageTitle ?? pkg?.Title ?? "Training Package",
                            PackageDescription = pkg?.Description,
                            PackageType = detail.PackageType ?? pkg?.PackageType ?? "BOTH",
                            DurationDays = detail.PackageDurationDays ?? pkg?.DurationDays,
                            SessionCount = pkg?.SessionCount,
                            PricePaid = detail.PackagePrice ?? order.TotalAmount,
                            OrderStatus = order.OrderStatus,
                            OrderCode = paymentCode,
                            PurchasedAt = order.CreatedAt,
                            ThumbnailUrl = thumbnailUrl,
                            TrainingPlanId = plan?.TrainingPlanId,
                            PlanStatus = plan?.Status,
                            MealPlanId = mealPlan?.MealPlanId,
                            MealPlanStatus = mealPlan?.Status,
                            PendingWorkoutReviewsCount = pendingWorkoutReviews,
                            PendingMealReviewsCount = pendingMealReviews
                        };

                        ComputeScheduleHealth(pkgDto, plan, mealPlan, today);
                        packages.Add(pkgDto);
                    }
                }

                var totalSpent = packages.Sum(p => p.PricePaid ?? 0);
                var latestDate = packages.Count > 0 ? packages.Max(p => p.PurchasedAt) : null;

                return new CoachTraineeGroupDto
                {
                    TraineeId = group.Key,
                    FullName = traineeName,
                    Email = traineeEmail,
                    PhoneNumber = traineePhone,
                    AvatarUrl = traineeAvatar,
                    TotalOrdersCount = packages.Count,
                    TotalSpent = totalSpent,
                    LatestPurchasedAt = latestDate,
                    TotalPendingReviewsCount = packages.Sum(p => p.PendingWorkoutReviewsCount + p.PendingMealReviewsCount),
                    PurchasedPackages = packages.OrderByDescending(p => p.PurchasedAt).ToList()
                };
            })
            .Where(g => g.PurchasedPackages.Count > 0)
            .OrderByDescending(g => g.LatestPurchasedAt)
            .ToList();
    }

    private static void ComputeScheduleHealth(
        CoachTraineePackageOrderDto dto,
        TrainingPlan? plan,
        MealPlan? mealPlan,
        DateTime today)
    {
        // 1. Workout Schedule Health
        if (dto.PackageType != "MEAL")
        {
            if (plan == null)
            {
                dto.WorkoutScheduleStatus = "NO_PLAN";
                dto.WorkoutScheduleStatusText = "No workout plan created";
            }
            else if (string.Equals(plan.Status, "DRAFT", StringComparison.OrdinalIgnoreCase))
            {
                dto.WorkoutScheduleStatus = "NO_PLAN";
                dto.WorkoutScheduleStatusText = "Draft plan (DRAFT)";
            }
            else if (plan.StartDate.HasValue && plan.EndDate.HasValue)
            {
                var startDate = plan.StartDate.Value.Date;
                var endDate = plan.EndDate.Value.Date;
                int remainingDays = Math.Max(0, (endDate - today).Days);
                dto.RemainingDays = remainingDays;

                var scheduledDates = plan.TrainingPlanExercises
                    .Where(e => !string.IsNullOrWhiteSpace(e.ExerciseName))
                    .Select(e => TrainingPlanService.GetSessionDate(startDate, e.WeekNumber ?? 1, e.DayNumber ?? 1).Date)
                    .Distinct()
                    .OrderBy(d => d)
                    .ToList();

                var maxSessions = dto.SessionCount;
                if (maxSessions.HasValue && maxSessions.Value > 0)
                {
                    int remainingSessions = maxSessions.Value - scheduledDates.Count;
                    dto.RemainingSessions = remainingSessions;

                    if (remainingSessions <= 0)
                    {
                        dto.WorkoutScheduleStatus = "COMPLETED";
                        dto.WorkoutScheduleStatusText = $"Fully scheduled: {scheduledDates.Count}/{maxSessions.Value} sessions";
                    }
                    else
                    {
                        var upcomingSessions = scheduledDates.Where(d => d >= today).ToList();
                        dto.NextWorkoutDate = upcomingSessions.FirstOrDefault();

                        if (upcomingSessions.Count == 0)
                        {
                            dto.WorkoutScheduleStatus = "URGENT";
                            dto.WorkoutScheduleStatusText = $"Remaining: {remainingSessions} sessions - No upcoming session";
                        }
                        else if (upcomingSessions.Count == 1)
                        {
                            var next = upcomingSessions[0];
                            int daysUntil = (next - today).Days;
                            if (daysUntil <= 1)
                            {
                                dto.WorkoutScheduleStatus = "URGENT";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingSessions} sessions - Last session: {next:dd/MM}";
                            }
                            else if (daysUntil <= 3)
                            {
                                dto.WorkoutScheduleStatus = "WARNING";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingSessions} sessions - Next: {next:dd/MM}";
                            }
                            else
                            {
                                dto.WorkoutScheduleStatus = "SAFE";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingSessions} sessions - Next: {next:dd/MM}";
                            }
                        }
                        else
                        {
                            dto.WorkoutScheduleStatus = "SAFE";
                            dto.WorkoutScheduleStatusText = $"Remaining: {remainingSessions} sessions - Next: {upcomingSessions[0]:dd/MM}";
                        }
                    }
                }
                else // Flexible package (SessionCount == null)
                {
                    if (remainingDays <= 0)
                    {
                        dto.WorkoutScheduleStatus = "COMPLETED";
                        dto.WorkoutScheduleStatusText = "Package expired";
                    }
                    else
                    {
                        var upcomingSessions = scheduledDates.Where(d => d >= today).ToList();
                        dto.NextWorkoutDate = upcomingSessions.FirstOrDefault();

                        if (upcomingSessions.Count == 0)
                        {
                            dto.WorkoutScheduleStatus = "URGENT";
                            dto.WorkoutScheduleStatusText = $"Remaining: {remainingDays} days - No upcoming session";
                        }
                        else if (upcomingSessions.Count == 1)
                        {
                            var next = upcomingSessions[0];
                            int daysUntil = (next - today).Days;
                            if (daysUntil <= 1)
                            {
                                dto.WorkoutScheduleStatus = "URGENT";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingDays} days - Last session: {next:dd/MM}";
                            }
                            else if (daysUntil <= 3)
                            {
                                dto.WorkoutScheduleStatus = "WARNING";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingDays} days - Next: {next:dd/MM}";
                            }
                            else
                            {
                                dto.WorkoutScheduleStatus = "SAFE";
                                dto.WorkoutScheduleStatusText = $"Remaining: {remainingDays} days - Next: {next:dd/MM}";
                            }
                        }
                        else
                        {
                            dto.WorkoutScheduleStatus = "SAFE";
                            dto.WorkoutScheduleStatusText = $"Remaining: {remainingDays} days - Next: {upcomingSessions[0]:dd/MM}";
                        }
                    }
                }
            }
        }

        // 2. Meal Schedule Health
        if (dto.PackageType != "WORKOUT")
        {
            if (mealPlan == null)
            {
                dto.MealScheduleStatus = "NO_PLAN";
                dto.MealScheduleStatusText = "No meal plan created";
            }
            else if (string.Equals(mealPlan.Status, "DRAFT", StringComparison.OrdinalIgnoreCase))
            {
                dto.MealScheduleStatus = "NO_PLAN";
                dto.MealScheduleStatusText = "Draft plan (DRAFT)";
            }
            else if (mealPlan.StartDate.HasValue && mealPlan.EndDate.HasValue)
            {
                var startDate = mealPlan.StartDate.Value.Date;
                var endDate = mealPlan.EndDate.Value.Date;
                var twoDaysAhead = today.AddDays(2);

                if (twoDaysAhead > endDate)
                {
                    dto.MealScheduleStatus = "SAFE";
                    dto.MealScheduleStatusText = "Meal plan completed through expiration";
                }
                else
                {
                    bool hasMealTwoDaysAhead = mealPlan.MealPlanItems.Any(i =>
                        !string.IsNullOrWhiteSpace(i.FoodDescription) &&
                        MealPlanService.GetSessionDate(startDate, i.WeekNumber ?? 1, i.DayNumber ?? 1).Date == twoDaysAhead);

                    if (hasMealTwoDaysAhead)
                    {
                        dto.MealScheduleStatus = "SAFE";
                        dto.MealScheduleStatusText = "Meal plan ready (>= 2 days)";
                    }
                    else
                    {
                        dto.MealScheduleStatus = "WARNING";
                        dto.MealScheduleStatusText = $"Missing meals for {twoDaysAhead:dd/MM}";
                    }
                }
            }
        }
    }

    private static OrderDto MapToOrderDto(Order o)
    {
        var details = o.OrderDetails ?? Enumerable.Empty<OrderDetail>();
        var orderCoachName = !string.IsNullOrWhiteSpace(o.Coach?.Coach?.FullName)
            ? o.Coach!.Coach!.FullName
            : details.Select(d => d.CoachName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

        return new OrderDto
        {
            OrderId = o.OrderId,
            BuyerId = o.BuyerId,
            BuyerName = !string.IsNullOrWhiteSpace(o.Buyer?.FullName) ? o.Buyer!.FullName : o.Buyer?.Email,
            BuyerEmail = o.Buyer?.Email,
            CoachId = o.CoachId,
            CoachName = orderCoachName,
            TotalAmount = o.TotalAmount,
            OrderStatus = o.OrderStatus,
            OrderType = o.OrderType,
            CreatedAt = o.CreatedAt,
            Details = details.Select(d => new OrderDetailDto
            {
                OrderDetailsId = d.OrderDetailsId,
                OrderId = d.OrderId,
                PackageId = d.PackageId,
                CoachSubscriptionPlansId = d.CoachSubscriptionPlansId,
                PackageTitle = !string.IsNullOrWhiteSpace(d.PackageTitle) ? d.PackageTitle : d.Package?.Title,
                PackageDurationDays = d.PackageDurationDays ?? d.Package?.DurationDays,
                CoachName = !string.IsNullOrWhiteSpace(d.CoachName)
                    ? d.CoachName
                    : (!string.IsNullOrWhiteSpace(o.Coach?.Coach?.FullName)
                        ? o.Coach!.Coach!.FullName
                        : d.Package?.Coach?.Coach?.FullName),
                PackagePrice = d.PackagePrice ?? d.Package?.Price,
                PackageType = !string.IsNullOrWhiteSpace(d.PackageType) ? d.PackageType : (d.Package?.PackageType ?? "BOTH"),
                CreatedAt = d.CreatedAt
            }).ToList()
        };
    }
}
