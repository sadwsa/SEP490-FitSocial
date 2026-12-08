using FitSocial.Client.Models.Coaches;
using FitSocial.Client.Models.Common;
using FitSocial.Client.Services.Http;
using System;
using System.Collections.Generic;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FitSocial.Client.Services.Coaches;

public class CoachService : ICoachService
{
    private readonly ApiClient _apiClient;
    private const string BaseEndpoint = "coaches";
    private static List<BankItemDto>? _cachedBanks;
    public CoachService(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public async Task<ApiResponse<PagedResult<CoachListDto>>> GetAllCoachesAsync(string? searchKeyword = null, int? minExperience = null, string? sortBy = null, int pageNumber = 1, int pageSize = 6, CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(searchKeyword))
            queryParts.Add($"searchKeyword={Uri.EscapeDataString(searchKeyword.Trim())}");

        if (minExperience.HasValue && minExperience.Value > 0)
            queryParts.Add($"minExperience={minExperience.Value}");

        if (!string.IsNullOrWhiteSpace(sortBy))
            queryParts.Add($"sortBy={Uri.EscapeDataString(sortBy.Trim())}");

        queryParts.Add($"pageNumber={pageNumber}");
        queryParts.Add($"pageSize={pageSize}");

        var queryString = "?" + string.Join("&", queryParts);
        return await _apiClient.GetAsync<PagedResult<CoachListDto>>($"{BaseEndpoint}{queryString}", cancellationToken);
    }

    public async Task<ApiResponse<List<TopCoachDto>>> GetTopCoachesAsync(int count = 5)
    {
        return await _apiClient.GetAsync<List<TopCoachDto>>($"{BaseEndpoint}/top?count={count}");
    }
    public async Task<FitSocial.Client.Models.Common.ApiResponse<bool>> UpdateReviewAsync(Guid reviewId, FitSocial.Client.Models.Coaches.UpdateReviewDto dto)
    {
        return await _apiClient.PutAsync<FitSocial.Client.Models.Coaches.UpdateReviewDto, bool>($"{BaseEndpoint}/reviews/{reviewId}", dto);
    }

    public async Task<ApiResponse<List<CoachBankAccountDto>>> GetBankAccountsAsync()
    {
        return await _apiClient.GetAsync<List<CoachBankAccountDto>>($"{BaseEndpoint}/bank-accounts");
    }

    public async Task<ApiResponse<CoachBankAccountDto>> AddBankAccountAsync(CreateCoachBankAccountDto dto)
    {
        return await _apiClient.PostAsync<CreateCoachBankAccountDto, CoachBankAccountDto>($"{BaseEndpoint}/bank-accounts", dto);
    }

    public async Task<ApiResponse<CoachBankAccountDto>> UpdateBankAccountAsync(Guid bankId, CreateCoachBankAccountDto dto)
    {
        return await _apiClient.PutAsync<CreateCoachBankAccountDto, CoachBankAccountDto>($"{BaseEndpoint}/bank-accounts/{bankId}", dto);
    }

    public async Task<ApiResponse<bool>> SetDefaultBankAccountAsync(Guid bankId)
    {
        return await _apiClient.PutAsync<object, bool>($"{BaseEndpoint}/bank-accounts/{bankId}/default", new { });
    }

    public async Task<ApiResponse<bool>> DeleteBankAccountAsync(Guid bankId)
    {
        return await _apiClient.DeleteAsync<bool>($"{BaseEndpoint}/bank-accounts/{bankId}");
    }

    public async Task<ApiResponse<string?>> LookupBankAccountAsync(string bin, string accountNumber)
    {
        return await _apiClient.GetAsync<string?>($"{BaseEndpoint}/bank-accounts/lookup?bin={Uri.EscapeDataString(bin)}&accountNumber={Uri.EscapeDataString(accountNumber)}");
    }

    public async Task<ApiResponse<CoachApplicationListResponseDto>> GetCoachApplicationsAsync(
        string? search = null,
        string? status = null,
        int? minExperience = null,
        int? maxExperience = null,
        string? sortBy = null,
        int pageNumber = 1,
        int pageSize = 10)
    {
        var queryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(search))
            queryParts.Add($"search={Uri.EscapeDataString(search.Trim())}");

        if (!string.IsNullOrWhiteSpace(status))
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");

        if (minExperience.HasValue)
            queryParts.Add($"minExperience={minExperience.Value}");

        if (maxExperience.HasValue)
            queryParts.Add($"maxExperience={maxExperience.Value}");

        if (!string.IsNullOrWhiteSpace(sortBy))
            queryParts.Add($"sortBy={Uri.EscapeDataString(sortBy.Trim())}");

        queryParts.Add($"pageNumber={pageNumber}");
        queryParts.Add($"pageSize={pageSize}");

        var queryString = "?" + string.Join("&", queryParts);
        return await _apiClient.GetAsync<CoachApplicationListResponseDto>($"{BaseEndpoint}/applications{queryString}");
    }


    public async Task<ApiResponse<CoachApplicationDetailDto>> GetCoachApplicationDetailsAsync(Guid coachId)
    {
        return await _apiClient.GetAsync<CoachApplicationDetailDto>($"{BaseEndpoint}/applications/{coachId}");
    }

    public async Task<ApiResponse<CoachApplicationStatusCountsDto>> GetCoachApplicationStatusCountsAsync()
    {
        return await _apiClient.GetAsync<CoachApplicationStatusCountsDto>($"{BaseEndpoint}/applications/status-counts");
    }

    public async Task<ApiResponse<CoachApplicationDetailDto>> ApproveCoachApplicationAsync(
        Guid coachId,
        ApproveCoachApplicationRequestModel? request = null)
    {
        return await _apiClient.PostAsync<ApproveCoachApplicationRequestModel, CoachApplicationDetailDto>(
            $"{BaseEndpoint}/applications/{coachId}/approve", request ?? new ApproveCoachApplicationRequestModel());
    }

    public async Task<ApiResponse<CoachApplicationDetailDto>> RejectCoachApplicationAsync(
        Guid coachId,
        RejectCoachApplicationRequestModel? request = null)
    {
        return await _apiClient.PostAsync<RejectCoachApplicationRequestModel, CoachApplicationDetailDto>(
            $"{BaseEndpoint}/applications/{coachId}/reject", request ?? new RejectCoachApplicationRequestModel());
    }

    public async Task<ApiResponse<CoachApplicationDetailDto>> ReviewCertificateAsync(
        Guid coachId,
        Guid certificateId,
        ReviewCertificateRequestModel request)
    {
        return await _apiClient.PostAsync<ReviewCertificateRequestModel, CoachApplicationDetailDto>(
            $"{BaseEndpoint}/applications/{coachId}/certificates/{certificateId}/review", request);
    }
   
    private static readonly List<BankItemDto> FallbackVietnameseBanks = new()
    {
        new BankItemDto { Id = 1, Name = "Ngân hàng TMCP Á Châu", Code = "ACB", Bin = "970416", ShortName = "ACB" },
        new BankItemDto { Id = 2, Name = "Ngân hàng Nông nghiệp và Phát triển Nông thôn Việt Nam", Code = "VBA", Bin = "970405", ShortName = "Agribank" },
        new BankItemDto { Id = 3, Name = "Ngân hàng TMCP Đầu tư và Phát triển Việt Nam", Code = "BIDV", Bin = "970418", ShortName = "BIDV" },
        new BankItemDto { Id = 4, Name = "Ngân hàng TMCP Xuất Nhập khẩu Việt Nam", Code = "EIB", Bin = "970431", ShortName = "Eximbank" },
        new BankItemDto { Id = 5, Name = "Ngân hàng TMCP Phát triển Thành phố Hồ Chí Minh", Code = "HDB", Bin = "970437", ShortName = "HDBank" },
        new BankItemDto { Id = 6, Name = "Ngân hàng TMCP Lộc Phát Việt Nam", Code = "LPB", Bin = "970449", ShortName = "LPBank" },
        new BankItemDto { Id = 7, Name = "Ngân hàng TMCP Quân đội", Code = "MB", Bin = "970422", ShortName = "MBBank" },
        new BankItemDto { Id = 8, Name = "Ngân hàng TMCP Hàng Hải", Code = "MSB", Bin = "970426", ShortName = "MSB" },
        new BankItemDto { Id = 9, Name = "Ngân hàng TMCP Phương Đông", Code = "OCB", Bin = "970448", ShortName = "OCB" },
        new BankItemDto { Id = 10, Name = "Ngân hàng TMCP Sài Gòn Thương Tín", Code = "STB", Bin = "970403", ShortName = "Sacombank" },
        new BankItemDto { Id = 11, Name = "Ngân hàng TMCP Đông Nam Á", Code = "SEAB", Bin = "970440", ShortName = "SeABank" },
        new BankItemDto { Id = 12, Name = "Ngân hàng TMCP Sài Gòn - Hà Nội", Code = "SHB", Bin = "970443", ShortName = "SHB" },
        new BankItemDto { Id = 13, Name = "Ngân hàng TMCP Kỹ thương Việt Nam", Code = "TCB", Bin = "970407", ShortName = "Techcombank" },
        new BankItemDto { Id = 14, Name = "Ngân hàng TMCP Tiên Phong", Code = "TPB", Bin = "970423", ShortName = "TPBank" },
        new BankItemDto { Id = 15, Name = "Ngân hàng TMCP Quốc tế Việt Nam", Code = "VIB", Bin = "970441", ShortName = "VIB" },
        new BankItemDto { Id = 16, Name = "Ngân hàng TMCP Ngoại thương Việt Nam", Code = "VCB", Bin = "970436", ShortName = "Vietcombank" },
        new BankItemDto { Id = 17, Name = "Ngân hàng TMCP Công thương Việt Nam", Code = "ICB", Bin = "970415", ShortName = "VietinBank" },
        new BankItemDto { Id = 18, Name = "Ngân hàng TMCP Việt Nam Thịnh Vượng", Code = "VPB", Bin = "970432", ShortName = "VPBank" }
    };

    public async Task<List<BankItemDto>> GetVietnameseBanksAsync()
    {
        if (_cachedBanks != null && _cachedBanks.Any())
        {
            return _cachedBanks;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var res = await http.GetFromJsonAsync<VietQrBanksResponse>("https://api.vietqr.io/v2/banks");
            if (res?.Data?.Any() == true)
            {
                _cachedBanks = res.Data.OrderBy(b => b.ShortName).ToList();
                return _cachedBanks;
            }
        }
        catch (Exception)
        {
            // Fall back to curated offline NAPAS bank list so the payout form stays usable if VietQR is unreachable.
        }

        return FallbackVietnameseBanks.OrderBy(b => b.ShortName).ToList();
    }
}
