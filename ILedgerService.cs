using InsuranceClaimsAPI.DTO;
using System.Numerics;

namespace InsuranceClaimsAPI.Services
{
    public interface ILedgerService
    {

        Task<List<PolicyDropDownDtO>> GetPolicyDropdownAsync(int memberId);
     
      
            Task<int> AddLedgerAsync(CreateMemberLedgerDto dto);

        Task<IEnumerable<MemberVaultDTO>> GetEnvelopeByMemberIDAsync(int memberId, int ? documentTypeId, HttpRequest request, string storagePath);

        Task<List<GetLedgerDto>> GetLedgersByMemberIdAsync(LedgerFilterDto filter);

        Task<List<GetMemberLedgerDetailDto_sub>>
         GetDetailsByMemLedIdAsync_sub(int memLedId, HttpRequest request);

        Task<bool> UpdateLedgerAsync(UpdateMemberLedgerDto dto, CancellationToken ct = default);
        Task<bool> DeleteLedgerDetailAsync(int memLDID);


        Task<List<GetLedgerDto>> GetPendingBillReviewLedgersAsync(LedgerFilterDto filter);
        Task<List<GetLedgerDto>> GetComplexLedgersAsync(LedgerFilterDto filter);

        Task<IEnumerable<LedgerAttachedDocumentDTO>>
                GetLedgerAttachedDocumentsAsync(
                    int ledgerId,
                    HttpRequest request);


        //Complex CASE

        Task<ClaimSummaryResponseDto?> GetComplexClaimSummary(int memLedId);

        Task<string> ScheduleComplexCaseAsync(ScheduleComplexCaseDto dto);



    }









}



