using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FitSocial.Application.DTOs.Common;
using FitSocial.Application.Interfaces;
using FitSocial.Application.Services;
using FitSocial.Domain.Entities;
using FitSocial.Domain.Interfaces;
using FitSocial.UnitTests.Common;
using Moq;
using Xunit;

namespace FitSocial.UnitTests;

public class ViewCoachPayoutListServiceTests
{
    private readonly Mock<IPayoutRepository> _payouts = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<ICoachBankAccountRepository> _banks = new();
    private readonly Mock<IReportRepository> _reports = new();
    private readonly Mock<IEncryptionService> _encryption = new();
    private readonly Mock<IBankTransferGateway> _gateway = new();
    private readonly Mock<IAuditLogRepository> _auditLogs = new();
    private readonly Mock<INotificationRepository> _notifications = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();

    public static TheoryData<ViewCoachPayoutListTestCase> TestCases
    {
        get
        {
            var data = new TheoryData<ViewCoachPayoutListTestCase>();
            var assembly = typeof(ViewCoachPayoutListServiceTests).Assembly;
            using var stream = assembly.GetManifestResourceStream("FitSocial.UnitTests.TestData.ViewCoachPayoutListTestCases.csv");
            if (stream == null) return data;
            using var reader = new StreamReader(stream);
            var rows = CsvTestHelper.ParseCsv(reader.ReadToEnd());
            if (rows.Count <= 1) return data;
            var header = rows[0];
            var index = header.Select((name, i) => (name.Trim(), i)).ToDictionary(x => x.Item1, x => x.Item2);
            foreach (var row in rows.Skip(1))
            {
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                data.Add(new ViewCoachPayoutListTestCase
                {
                    UtcId = CsvTestHelper.Get(row, index, "UTCID"),
                    Type = CsvTestHelper.Get(row, index, "Type"),
                    Result_HasPayouts = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_HasPayouts")),
                    Result_PayoutStatus = CsvTestHelper.Get(row, index, "Result_PayoutStatus"),
                    Result_FutureCycle = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_FutureCycle")),
                    Result_NetAmount = decimal.TryParse(CsvTestHelper.Get(row, index, "Result_NetAmount"), out var na) ? na : 0m,
                    Result_HasBank = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_HasBank")),
                    Result_ReportCount = int.TryParse(CsvTestHelper.Get(row, index, "Result_ReportCount"), out var rc) ? rc : 0,
                    Result_CoachNameNull = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_CoachNameNull")),
                    Result_CoachEmailNull = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_CoachEmailNull")),
                    Result_ProcessedByNameNull = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_ProcessedByNameNull")),
                    Result_ProcessedByEmailNull = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_ProcessedByEmailNull")),
                    Result_AmountsNull = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "Result_AmountsNull")),
                    StatusFilter = CsvTestHelper.Get(row, index, "StatusFilter"),
                    ExpectedSuccess = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "ExpectedSuccess")),
                    ExpectedMessage = CsvTestHelper.Get(row, index, "ExpectedMessage"),
                    ExpectedCanProcess = CsvTestHelper.ParseBool(CsvTestHelper.Get(row, index, "ExpectedCanProcess")),
                    ExpectedBlockReason = CsvTestHelper.Get(row, index, "ExpectedBlockReason")
                });
            }
            return data;
        }
    }

    private PayoutService CreateSut()
    {
        return new PayoutService(
            _payouts.Object, _users.Object, _banks.Object, _reports.Object, _encryption.Object,
            _gateway.Object, _auditLogs.Object, _notifications.Object, _unitOfWork.Object);
    }

    [Theory]
    [MemberData(nameof(TestCases))]
    public async Task ViewCoachPayoutListTest(ViewCoachPayoutListTestCase tc)
    {
        _payouts.Reset();
        _banks.Reset();
        _reports.Reset();

        var payouts = new List<Payout>();
        if (tc.Result_HasPayouts)
        {
            var coachUser = new User
            {
                FullName = tc.Result_CoachNameNull ? null : "Coach Name",
                Email = tc.Result_CoachEmailNull ? null : "coach@example.com"
            };
            var processedBy = new User
            {
                FullName = tc.Result_ProcessedByNameNull ? null : "Staff Name",
                Email = tc.Result_ProcessedByEmailNull ? null : "staff@example.com"
            };
            var item = new PayoutItem
            {
                PayoutItemId = Guid.NewGuid(),
                GrossAmount = 100000m,
                RefundAdjustment = tc.Result_AmountsNull ? null : 0m,
                Status = "PROCESSED"
            };
            payouts.Add(new Payout
            {
                PayoutId = Guid.NewGuid(),
                CoachId = Guid.NewGuid(),
                PayoutMonth = tc.Result_FutureCycle ? 12 : DateTime.UtcNow.Month,
                PayoutYear = tc.Result_FutureCycle ? 2099 : DateTime.UtcNow.Year,
                Status = tc.Result_PayoutStatus,
                Coach = new CoachProfile { Coach = coachUser },
                ProcessedByNavigation = processedBy,
                TotalGrossAmount = tc.Result_AmountsNull ? null : 100000m,
                SystemCommissionAmount = tc.Result_AmountsNull ? null : 10000m,
                TaxAmount = tc.Result_AmountsNull ? null : 0m,
                NetPayoutAmount = tc.Result_NetAmount,
                PayoutItems = new List<PayoutItem> { item }
            });
        }
        _payouts.Setup(p => p.ListHistoryAsync(It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(payouts);

        _banks.Setup(b => b.ListActiveByCoachIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(tc.Result_HasBank
                ? new List<CoachBankAccount> { new() { BankId = Guid.NewGuid(), IsActive = true } }
                : new List<CoachBankAccount>());
        _reports.Setup(r => r.CountUnresolvedAgainstUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(tc.Result_ReportCount);

        var sut = CreateSut();
        var result = await sut.GetPayoutHistoryAsync(null, null, tc.StatusFilter, null);

        Assert.NotNull(result);
        Assert.True(result.Success == tc.ExpectedSuccess && result.Message == tc.ExpectedMessage,
            $"{tc.UtcId} ({tc.Type}): expected Success={tc.ExpectedSuccess}, Message=\"{tc.ExpectedMessage}\" but got Success={result.Success}, Message=\"{result.Message}\"");
        if (result.Data != null && result.Data.Count > 0)
        {
            Assert.Equal(tc.ExpectedCanProcess, result.Data[0].CanProcess);
            Assert.True((tc.ExpectedBlockReason ?? string.Empty) == (result.Data[0].BlockReason ?? string.Empty),
                $"{tc.UtcId}: expected BlockReason=\"{tc.ExpectedBlockReason}\" but got \"{result.Data[0].BlockReason}\"");
        }
    }

    public class ViewCoachPayoutListTestCase
    {
        public string UtcId { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public bool Result_HasPayouts { get; set; }
        public string Result_PayoutStatus { get; set; } = string.Empty;
        public bool Result_FutureCycle { get; set; }
        public decimal Result_NetAmount { get; set; }
        public bool Result_HasBank { get; set; }
        public int Result_ReportCount { get; set; }
        public bool Result_CoachNameNull { get; set; }
        public bool Result_CoachEmailNull { get; set; }
        public bool Result_ProcessedByNameNull { get; set; }
        public bool Result_ProcessedByEmailNull { get; set; }
        public bool Result_AmountsNull { get; set; }
        public string StatusFilter { get; set; } = string.Empty;
        public bool ExpectedSuccess { get; set; }
        public string ExpectedMessage { get; set; } = string.Empty;
        public bool ExpectedCanProcess { get; set; }
        public string ExpectedBlockReason { get; set; } = string.Empty;
        public override string ToString() => UtcId;
    }
}