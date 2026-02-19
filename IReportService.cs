using InsuranceClaimsAPI.DTO;

namespace InsuranceClaimsAPI.Services
{
    public interface IReportService
    {


        Task<PagedResult<EligibilityReportSummaryDto>>
                    GetEligibilityReportAsync(EligibilityReportFilterDto filter);

        Task<PagedResult<NonActiveMemberSummaryDto>>
       GetNonActiveMembersAsync_REPORT(NonActiveMemberFilterDto filter);


        Task<PagedResult<PendingLedgerReportSummaryDto>>
       GetPendingLedgerReportAsync(PendingLedgerReportFilterDto filter);

        Task<PagedResult<BillReportSummaryDto>>
      GetNewBillsReportAsync(BillReportFilterDto filter);

        Task<PagedResult<PendingBillReviewReportSummaryDto>>
       GetPendingBillReviewReportAsync(PendingBillReviewReportFilterDto filter);


        Task<byte[]> ExportNonActiveMembersToExcelAsync(
            NonActiveMemberFilterDto filter);
        

             Task<PagedResult<ComplexReviewReportSummaryDto>>
       GetComplexReviewReportAsync(ComplexReportFilterDto filter);

    }
}
