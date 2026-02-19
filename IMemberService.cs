using InsuranceClaimsAPI.DTO;

using InsuranceClaimsAPI.Models;

namespace InsuranceClaimsAPI.Services
{
    public interface IMemberService
    {
        Task<List<FamilyMemberDto>> GetFamilyMembersAsync(int memberId);
        Task<MemberCardDto> GetMemberCardByIdAsync(int memberId);
        Task<List<FamilyInsuranceDTO>> GetMemberInsuranceByMemberID_memberdetailspage(int memberId);
        Task<string> UpdateInsuranceAndEligibilityAsync(MemberInsuranceUpdateDTO dto);



    }


}
