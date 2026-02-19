using InsuranceClaimsAPI.DTO;

namespace InsuranceClaimsAPI.Services
{
    public interface IDashboardService
    {
        Task<DashboardFamilyRegistrationsDto> GetFamilyRegistrationsAsync(DashboardFilterDto? filter = null);
        Task<DashboardEligibilityDataDto> GetEligibilityChecksAsync(
         DashboardFilterDto? filter = null);

        //Task<DashboardEligibilityDataDto> GetEligibilityChecksAsync(DashboardFilterDto? filter = null);
        Task<DashboardBillReviewDataDto> GetBillReviewCasesAsync(DashboardFilterDto? filter = null);
        Task<DashboardComplexCasesDataDto> GetComplexCasesAsync(DashboardFilterDto? filter = null);
        Task<DashboardChartDataDto> GetOverallRevenueAsync(DashboardFilterDto? filter = null);
    }
}

