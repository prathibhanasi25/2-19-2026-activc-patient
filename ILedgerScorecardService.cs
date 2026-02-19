using InsuranceClaimsAPI.DTO;

namespace InsuranceClaimsAPI.Services
{
    public interface ILedgerScorecardService
    {
        Task<PatientReviewHeaderDto?> GetPatientReviewHeaderAsync(int memLedId);
        Task<List<LedgerDocumentCountDto>> GetLedgerDocumentCountsAsync(int memLedId);
       
        Task<SaveMemberScoreCardResponseDto> SaveMemberScoreCardAsync(
         SaveMemberScoreCardRequestDto request);

        Task<SaveMemberScoreCardResponseDto> UpdateMemberScoreCardAsync(
           int memSCID,
           SaveMemberScoreCardRequestDto request);

        Task<GetMemberScoreCardResponseDto?> GetScoreCardByMemLedIDAsync(int memLedID);
        // populating
        Task<List<ChecklistItemDto>> GetSecBChecklistAsync();
        Task<List<ChecklistItemDto>> GetSecCChecklistAsync();
        Task<List<ChecklistItemDto>> GetSecDChecklistAsync();
      
 Task<List<FamilyInsuranceDTO>>
GetMemberInsuranceByLedger_EligibilityScoreCard(int memLedId);

        Task<List<GetMemberLedgerDetailDto_sub>>
          GetDetailsByMemLedIdAsync_Scorecard(int memLedId);


        Task<List<LedgerDocumentDto_scorecardpopup>> GetLedgerDocumentsAsync_scorecard(
                   int memLedId,
                   int documentTypeId,
                   HttpRequest request
               );

    }
}
