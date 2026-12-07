using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FitSocial.Application.DTOs.Payouts;
using FitSocial.Application.DTOs.Refunds;
using FitSocial.Application.Exceptions;
using FitSocial.Application.Interfaces;
using FitSocial.Application.Services;
using FitSocial.Domain.Constants;
using FitSocial.Domain.Entities;
using FitSocial.Domain.Interfaces;
using Moq;
using Xunit;

namespace FitSocial.UnitTests;

public class ProcessRefundRequestServiceTests
{
    private readonly Mock<IRefundRequestRepository> _refundRepoMock;
    private readonly Mock<IOrderRepository> _orderRepoMock;
    private readonly Mock<IUnitOfWork> _unitOfWorkMock;
    private readonly Mock<IAuditLogRepository> _auditLogRepoMock;
    private readonly Mock<INotificationRepository> _notificationRepoMock;
    private readonly Mock<ITrainingPlanRepository> _trainingPlanRepoMock;
    private readonly Mock<ITermsAndPolicyRepository> _termsRepoMock;
    private readonly RefundRequestService _service;

    public ProcessRefundRequestServiceTests()
    {
        _refundRepoMock = new Mock<IRefundRequestRepository>();
        _orderRepoMock = new Mock<IOrderRepository>();
        _unitOfWorkMock = new Mock<IUnitOfWork>();
        _auditLogRepoMock = new Mock<IAuditLogRepository>();
        _notificationRepoMock = new Mock<INotificationRepository>();
        _trainingPlanRepoMock = new Mock<ITrainingPlanRepository>();
        _termsRepoMock = new Mock<ITermsAndPolicyRepository>();

        _unitOfWorkMock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _service = new RefundRequestService(
            _refundRepoMock.Object,
            _orderRepoMock.Object,
            _unitOfWorkMock.Object,
            _auditLogRepoMock.Object,
            _notificationRepoMock.Object,
            _trainingPlanRepoMock.Object,
            _termsRepoMock.Object);
    }

    private static RefundRequest CreateRefundRequest(
        Guid? id = null,
        Guid? orderId = null,
        Guid? userId = null,
        string status = "PENDING",
        decimal amount = 500000m)
    {
        var reqId = id ?? Guid.NewGuid();
        var ordId = orderId ?? Guid.NewGuid();
        var usrId = userId ?? Guid.NewGuid();

        var order = new Order
        {
            OrderId = ordId,
            BuyerId = usrId,
            TotalAmount = amount,
            OrderStatus = PaymentConstants.OrderStatusPaid,
            CreatedAt = DateTime.UtcNow.AddDays(-2),
            PayoutItems = new List<PayoutItem>(),
            Payments = new List<Payment>
            {
                new()
                {
                    PaymentId = Guid.NewGuid(),
                    OrderId = ordId,
                    Amount = amount,
                    Status = PaymentConstants.PaymentStatusSuccess,
                    ProcessedAt = DateTime.UtcNow.AddDays(-2)
                }
            },
            OrderDetails = new List<OrderDetail>
            {
                new()
                {
                    OrderDetailsId = Guid.NewGuid(),
                    OrderId = ordId,
                    PackageTitle = "Personal Training 1-on-1",
                    PackagePrice = amount,
                    PackageDurationDays = 30
                }
            }
        };

        return new RefundRequest
        {
            RefundRequestId = reqId,
            OrderId = ordId,
            RequestedBy = usrId,
            RequestedAmount = amount,
            Status = status,
            Reason = "Schedule conflict",
            RequestedAt = DateTime.UtcNow.AddDays(-1),
            CreatedAt = DateTime.UtcNow.AddDays(-1),
            Order = order,
            RequestedByNavigation = new User
            {
                UserId = usrId,
                FullName = "Nguyen Van A",
                Email = "trainee@example.com"
            }
        };
    }

    #region Normal Cases (N)

    /// <summary>
    /// UTCID01 - ProcessRefundRequestAsync_StatusApproved_CallsApproveAndReturnsSuccess
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "APPROVED"
    /// - ApprovedAmount: 500000
    /// - StaffNote: "Refund approved by staff"
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: Return ApiResponseDto<RefundRequestDto> with Success=true
    /// Type: N
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_StatusApproved_CallsApproveAndReturnsSuccess()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "APPROVED",
            ApprovedAmount = 500000m,
            StaffNote = "Refund approved by staff",
            RefundTransactionRef = "TXREF123456"
        };

        // Act
        var result = await _service.ProcessRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("APPROVED", result.Data.Status);
        Assert.Equal(500000m, result.Data.ApprovedAmount);
        Assert.Equal(staffId, item.ReviewedBy);
        Assert.Equal(PaymentConstants.OrderStatusRefunded, item.Order.OrderStatus);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// UTCID02 - ProcessRefundRequestAsync_StatusApprovedMinimalData_UsesDefaultAmountAndSucceeds
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "APPROVED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: Return ApiResponseDto<RefundRequestDto> with Success=true
    /// Type: N
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_StatusApprovedMinimalData_UsesDefaultAmountAndSucceeds()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "APPROVED",
            ApprovedAmount = null,
            StaffNote = null
        };

        // Act
        var result = await _service.ProcessRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("APPROVED", result.Data.Status);
        Assert.Equal(500000m, result.Data.ApprovedAmount);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// UTCID03 - ProcessRefundRequestAsync_StatusRejectedWithNote_CallsRejectAndReturnsSuccess
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "REJECTED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: "Invalid refund evidence provided"
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: Return ApiResponseDto<RefundRequestDto> with Success=true
    /// Type: N
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_StatusRejectedWithNote_CallsRejectAndReturnsSuccess()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "REJECTED",
            StaffNote = "Invalid refund evidence provided"
        };

        // Act
        var result = await _service.ProcessRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("REJECTED", result.Data.Status);
        Assert.Equal("Invalid refund evidence provided", item.StaffNote);
        Assert.Equal(staffId, item.ReviewedBy);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// UTCID04 - ProcessRefundRequestAsync_StatusRejectedWithoutNote_UsesDefaultNoteAndSucceeds
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "REJECTED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: Return ApiResponseDto<RefundRequestDto> with Success=true
    /// Type: N
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_StatusRejectedWithoutNote_UsesDefaultNoteAndSucceeds()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "REJECTED",
            StaffNote = null // Triggers fallback to "Rejected by staff."
        };

        // Act
        var result = await _service.ProcessRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("REJECTED", result.Data.Status);
        Assert.Equal("Rejected by staff.", item.StaffNote);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// UTCID05 - ProcessRefundRequestAsync_StatusCaseInsensitiveAndWhitespace_ProcessesSuccessfully
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: " approved "
    /// - ApprovedAmount: empty/null
    /// - StaffNote: "Valid request"
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: Return ApiResponseDto<RefundRequestDto> with Success=true
    /// Type: N
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_StatusCaseInsensitiveAndWhitespace_ProcessesSuccessfully()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "  approved  ",
            StaffNote = "Valid request"
        };

        // Act
        var result = await _service.ProcessRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal("APPROVED", result.Data.Status);
    }

    #endregion

    #region Boundary Cases (B)

    /// <summary>
    /// UTCID06 - ProcessRefundRequestAsync_ApprovedAmountExceedsOrderTotal_ThrowsValidationException
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "APPROVED"
    /// - ApprovedAmount: 1000000
    /// - StaffNote: empty/null
    /// - DatabaseResults: Found ("PENDING")
    /// Expected: ValidationException
    /// Type: B
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_ApprovedAmountExceedsOrderTotal_ThrowsValidationException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 500000m);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto
        {
            Status = "APPROVED",
            ApprovedAmount = 1000000m // Greater than 500,000 VND
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto));
        Assert.Contains("cannot exceed the original paid amount", ex.Message);
    }

    #endregion

    #region Abnormal Cases (A)

    /// <summary>
    /// UTCID07 - ProcessRefundRequestAsync_InvalidStatusValue_ThrowsValidationException
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "CANCELLED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Not found
    /// Expected: ValidationException
    /// Type: A
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_InvalidStatusValue_ThrowsValidationException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var dto = new ProcessRefundRequestDto
        {
            Status = "CANCELLED"
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto));
        Assert.Equal("Status must be either 'APPROVED' or 'REJECTED'.", ex.Message);
    }

    /// <summary>
    /// UTCID08 - ProcessRefundRequestAsync_RefundRequestNotFound_ThrowsNotFoundException
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "APPROVED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Not found
    /// Expected: NotFoundException
    /// Type: A
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_RefundRequestNotFound_ThrowsNotFoundException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var dto = new ProcessRefundRequestDto { Status = "APPROVED" };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((RefundRequest?)null);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto));
        Assert.Equal("Refund request not found.", ex.Message);
    }

    /// <summary>
    /// UTCID09 - ProcessRefundRequestAsync_AlreadyProcessedRequest_ThrowsValidationException
    /// Condition:
    /// - Precondition: Database connection is active
    /// - Status: "APPROVED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Found ("APPROVED")
    /// Expected: ValidationException
    /// Type: A
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_AlreadyProcessedRequest_ThrowsValidationException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, status: "APPROVED");

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var dto = new ProcessRefundRequestDto { Status = "APPROVED" };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto));
        Assert.Contains("already been processed", ex.Message);
    }

    /// <summary>
    /// UTCID10 - ProcessRefundRequestAsync_RepositoryThrowsException_ThrowsException
    /// Condition:
    /// - Precondition: Database connection failure
    /// - Status: "APPROVED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Not found
    /// Expected: Exception ("Database connection failure")
    /// Type: A
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_RepositoryThrowsException_ThrowsException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var dto = new ProcessRefundRequestDto { Status = "APPROVED" };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Database connection failure"));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<Exception>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto));
        Assert.Equal("Database connection failure", ex.Message);
    }

    /// <summary>
    /// UTCID11 - ProcessRefundRequestAsync_CancelledToken_ThrowsOperationCanceledException
    /// Condition:
    /// - Precondition: Cancelled token
    /// - Status: "APPROVED"
    /// - ApprovedAmount: empty/null
    /// - StaffNote: empty/null
    /// - DatabaseResults: Not found
    /// Expected: OperationCanceledException
    /// Type: A
    /// Status: Passed
    /// </summary>
    [Fact]
    public async Task ProcessRefundRequestAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var dto = new ProcessRefundRequestDto { Status = "APPROVED" };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, cts.Token))
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _service.ProcessRefundRequestAsync(requestId, staffId, dto, cts.Token));
    }

    /// <summary>
    /// UTCID12 - ApproveRefundRequestAsync_BankingGatewayFails_SetsStatusDisbursementFailed
    /// Validates UC_39 separation of internal staff approval from external bank transfer failure.
    /// </summary>
    [Fact]
    public async Task ApproveRefundRequestAsync_BankingGatewayFails_SetsStatusDisbursementFailed()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var bankAccountRepoMock = new Mock<ICoachBankAccountRepository>();
        var encryptionMock = new Mock<IEncryptionService>();
        var gatewayMock = new Mock<IBankTransferGateway>();

        var encBytes = new byte[] { 1, 2, 3 };
        var bankAccount = new CoachBankAccount
        {
            BankId = Guid.NewGuid(),
            CoachId = item.RequestedBy,
            BankName = "Vietcombank",
            BankCode = "VCB",
            AccountName = "NGUYEN VAN A",
            EncryptedAccountNumber = encBytes,
            IsDefault = true,
            IsActive = true
        };

        bankAccountRepoMock.Setup(b => b.ListActiveByCoachIdAsync(item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CoachBankAccount> { bankAccount });
        encryptionMock.Setup(e => e.Decrypt(encBytes)).Returns("1234567890");

        gatewayMock.Setup(g => g.CreateTransferAsync(It.IsAny<BankTransferRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreatedTransfer(false, "GATEWAY-REF-FAIL", false, "FAILED", "Gateway connection timeout", null));

        var service = new RefundRequestService(
            _refundRepoMock.Object,
            _orderRepoMock.Object,
            _unitOfWorkMock.Object,
            _auditLogRepoMock.Object,
            _notificationRepoMock.Object,
            _trainingPlanRepoMock.Object,
            _termsRepoMock.Object,
            bankAccountRepository: bankAccountRepoMock.Object,
            encryptionService: encryptionMock.Object,
            bankTransferGateway: gatewayMock.Object);

        var dto = new ApproveRefundRequestDto
        {
            ApprovedAmount = 500000m,
            StaffNote = "Policy validated"
        };

        // Act
        var result = await service.ApproveRefundRequestAsync(requestId, staffId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(RefundConstants.StatusDisbursementFailed, result.Data.Status);
        Assert.Equal(RefundConstants.StatusDisbursementFailed, item.Status);
        Assert.Equal(staffId, item.ReviewedBy);
        Assert.Null(item.RefundedAt);
        Assert.Equal(PaymentConstants.OrderStatusRefundPending, item.Order.OrderStatus);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// UTCID13 - RetryDisbursementAsync_WhenStatusIsDisbursementFailed_RetriesAndSucceeds
    /// Validates UC_39 retry disbursement flow when bank connection recovers.
    /// </summary>
    [Fact]
    public async Task RetryDisbursementAsync_WhenStatusIsDisbursementFailed_RetriesAndSucceeds()
    {
        // Arrange
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, status: RefundConstants.StatusDisbursementFailed);
        item.ApprovedAmount = 500000m;
        item.ReviewedBy = staffId;
        item.ReviewedAt = DateTime.UtcNow.AddMinutes(-30);

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        var bankAccountRepoMock = new Mock<ICoachBankAccountRepository>();
        var encryptionMock = new Mock<IEncryptionService>();
        var gatewayMock = new Mock<IBankTransferGateway>();

        var encBytes = new byte[] { 1, 2, 3 };
        var bankAccount = new CoachBankAccount
        {
            BankId = Guid.NewGuid(),
            CoachId = item.RequestedBy,
            BankName = "Vietcombank",
            BankCode = "VCB",
            AccountName = "NGUYEN VAN A",
            EncryptedAccountNumber = encBytes,
            IsDefault = true,
            IsActive = true
        };

        bankAccountRepoMock.Setup(b => b.ListActiveByCoachIdAsync(item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CoachBankAccount> { bankAccount });
        encryptionMock.Setup(e => e.Decrypt(encBytes)).Returns("1234567890");

        gatewayMock.Setup(g => g.CreateTransferAsync(It.IsAny<BankTransferRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreatedTransfer(true, "GATEWAYREF123", true, "SUCCESS", null, "TXRETRY123"));

        var service = new RefundRequestService(
            _refundRepoMock.Object,
            _orderRepoMock.Object,
            _unitOfWorkMock.Object,
            _auditLogRepoMock.Object,
            _notificationRepoMock.Object,
            _trainingPlanRepoMock.Object,
            _termsRepoMock.Object,
            bankAccountRepository: bankAccountRepoMock.Object,
            encryptionService: encryptionMock.Object,
            bankTransferGateway: gatewayMock.Object);

        // Act
        var result = await service.RetryDisbursementAsync(requestId, staffId);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(RefundConstants.StatusApproved, result.Data.Status);
        Assert.Equal(RefundConstants.StatusApproved, item.Status);
        Assert.NotNull(item.RefundedAt);
        Assert.Equal(PaymentConstants.OrderStatusRefunded, item.Order.OrderStatus);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_Case2_FullScheduleSentZeroCompleted_DeductsStrictlyOneSession()
    {
        // Arrange: Coach published a full 10-session schedule within 7 days, Trainee completed 0 sessions
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Full Schedule Pack", SessionCount = 10, DurationDays = 30 };

        var exercises = new List<TrainingPlanExercise>();
        for (short d = 1; d <= 10; d++)
        {
            exercises.Add(new TrainingPlanExercise
            {
                TrainingPlanExerciseId = Guid.NewGuid(),
                WeekNumber = (short)((d - 1) / 5 + 1),
                DayNumber = (short)((d - 1) % 5 + 1),
                WorkoutCompletionLogs = new List<WorkoutCompletionLog>()
            });
        }

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-1),
            TrainingPlanExercises = exercises
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act
        var result = await _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto());

        // Assert: Strictly 1 session (100,000 VND) paid to Coach, 900,000 VND refunded to Trainee
        Assert.True(result.Success);
        Assert.Equal("CASE_2", result.Data!.RefundCase);
        Assert.Equal(900000m, result.Data.ApprovedAmount);
        Assert.Equal(100000m, result.Data.CoachPayoutAmount);
        Assert.Equal(0, result.Data.CompletedSessions);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_Case1_DraftPlanNotSent_Refunds100Percent()
    {
        // Arrange: Coach only saved a DRAFT plan (not published/active) within 7 days
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Draft Plan Pack", SessionCount = 10, DurationDays = 30 };

        var draftPlan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "DRAFT",
            PublishedAt = null,
            TrainingPlanExercises = new List<TrainingPlanExercise>
            {
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 1 }
            }
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(draftPlan);

        // Act
        var result = await _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto());

        // Assert: DRAFT (unsent) plan remains Case 1 -> 100% refund, 0 coach payout
        Assert.True(result.Success);
        Assert.Equal("CASE_1", result.Data!.RefundCase);
        Assert.Equal(1000000m, result.Data.ApprovedAmount);
        Assert.Equal(0m, result.Data.CoachPayoutAmount);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_Case2_FourCompletedSessionsWithin7Days_DeductsAllFourSessions()
    {
        // Arrange: 4 completed sessions within 7 days (not restricted to 1-2 sessions)
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Intensive Pack", SessionCount = 10, DurationDays = 30 };

        var exercises = new List<TrainingPlanExercise>();
        for (short d = 1; d <= 4; d++)
        {
            exercises.Add(new TrainingPlanExercise
            {
                TrainingPlanExerciseId = Guid.NewGuid(),
                WeekNumber = 1,
                DayNumber = d,
                WorkoutCompletionLogs = new List<WorkoutCompletionLog>
                {
                    new() { TraineeId = item.RequestedBy, Status = "COMPLETED" }
                }
            });
        }

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-2),
            TrainingPlanExercises = exercises
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act
        var result = await _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto());

        // Assert: 4 sessions * 100,000 = 400,000 coach payout, 600,000 trainee refund
        Assert.True(result.Success);
        Assert.Equal("CASE_2", result.Data!.RefundCase);
        Assert.Equal(600000m, result.Data.ApprovedAmount);
        Assert.Equal(400000m, result.Data.CoachPayoutAmount);
        Assert.Equal(4, result.Data.CompletedSessions);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_AllSessionsCompletedWithin7Days_ThrowsBusinessExceptionInsteadOfFullRefund()
    {
        // Arrange: 2-session package with all 2 sessions completed within 7 days (0 VND refundable)
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 400000m);
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Short Pack", SessionCount = 2, DurationDays = 7 };

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-2),
            TrainingPlanExercises = new List<TrainingPlanExercise>
            {
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 1, WorkoutCompletionLogs = new List<WorkoutCompletionLog> { new() { TraineeId = item.RequestedBy, Status = "COMPLETED" } } },
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 2, WorkoutCompletionLogs = new List<WorkoutCompletionLog> { new() { TraineeId = item.RequestedBy, Status = "COMPLETED" } } }
            }
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto()));
        Assert.Contains("completed all sessions", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_SubmittedOnDay6ApprovedOnDay9_PreservesCase2UsingRequestedAt()
    {
        // Arrange: Purchased 9 days ago, requested 3 days ago (Day 6 -> within 7 days), schedule sent, 0 completed
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        item.Order.CreatedAt = DateTime.UtcNow.AddDays(-9);
        item.Order.Payments.First().ProcessedAt = DateTime.UtcNow.AddDays(-9);
        item.RequestedAt = DateTime.UtcNow.AddDays(-3); // Day 6 after purchase
        item.CreatedAt = item.RequestedAt;

        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Anchored Pack", SessionCount = 10, DurationDays = 30 };

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-8),
            TrainingPlanExercises = new List<TrainingPlanExercise>
            {
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 1 }
            }
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act
        var result = await _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto());

        // Assert: Must stay CASE_2 (900,000 refund / 100,000 coach), NOT flip to CASE_3 or INELIGIBLE
        Assert.True(result.Success);
        Assert.Equal("CASE_2", result.Data!.RefundCase);
        Assert.True(result.Data.IsWithin7Days);
        Assert.Equal(900000m, result.Data.ApprovedAmount);
        Assert.Equal(100000m, result.Data.CoachPayoutAmount);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_Case3WithoutEvidence_ThrowsBusinessException()
    {
        // Arrange: Case 3 late schedule claim without any image evidence
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        item.Order.CreatedAt = DateTime.UtcNow.AddDays(-12);
        item.Order.Payments.First().ProcessedAt = DateTime.UtcNow.AddDays(-12);
        item.Reason = "Coach delayed schedule for 3 days";
        item.EvidenceUrls = null;

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto()));
        Assert.Contains("evidence", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ApproveRefundRequestAsync_MismatchedExplicitApprovedAmount_ThrowsValidationException()
    {
        // Arrange: Case 2 calculates 900,000 VND, but caller passes stale 1,000,000 VND
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, amount: 1000000m);
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Mismatch Pack", SessionCount = 10, DurationDays = 30 };

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-1),
            TrainingPlanExercises = new List<TrainingPlanExercise>
            {
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 1 }
            }
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.ApproveRefundRequestAsync(requestId, staffId, new ApproveRefundRequestDto { ApprovedAmount = 1000000m }));
        Assert.Contains("does not match", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetRefundRequestByIdAsync_ApprovedCase2_PreservesCase2InsteadOfHardcodingCase1()
    {
        // Arrange: Already APPROVED Case 2 request
        var requestId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var item = CreateRefundRequest(id: requestId, status: RefundConstants.StatusApproved, amount: 1000000m);
        item.ApprovedAmount = 900000m;
        var orderDetail = item.Order.OrderDetails.First();
        orderDetail.Package = new TrainingPackage { Title = "Approved Case 2 Pack", SessionCount = 10, DurationDays = 30 };

        var plan = new TrainingPlan
        {
            TrainingPlanId = Guid.NewGuid(),
            OrderDetailsId = orderDetail.OrderDetailsId,
            Status = "ACTIVE",
            PublishedAt = DateTime.UtcNow.AddDays(-1),
            TrainingPlanExercises = new List<TrainingPlanExercise>
            {
                new() { TrainingPlanExerciseId = Guid.NewGuid(), WeekNumber = 1, DayNumber = 1 }
            }
        };

        _refundRepoMock.Setup(r => r.GetByIdWithDetailsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(item);
        _trainingPlanRepoMock.Setup(t => t.GetTraineePlanWithLogsAsync(orderDetail.OrderDetailsId, item.RequestedBy, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        // Act
        var result = await _service.GetRefundRequestByIdAsync(requestId, staffId, isAdminOrStaff: true);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("CASE_2", result.Data!.RefundCase);
        Assert.Equal(900000m, result.Data.TraineeRefundAmount);
        Assert.Equal(100000m, result.Data.CoachPayoutAmount);
        Assert.Equal(10, result.Data.TotalSessions);
    }

    #endregion
}
