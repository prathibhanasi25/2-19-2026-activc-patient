using InsuranceClaimsAPI.DTO;


namespace InsuranceClaimsAPI.Services
{
    public interface IMemberLedgerPaymentService
    {
        

        Task<IEnumerable<GetMemberLedgerPaymentDto>> GetByMemLedIdAsync(int memLedId);

        Task<GetMemberLedgerPaymentDto> CreateAsync(MemberLedgerPaymentCreateDto dto);

        Task<GetMemberLedgerPaymentDto?> UpdateAsync(MemberLedgerPaymentUpdateDto dto);

        Task<bool> DeleteAsync(int paymentId, int deletedBy);
    }


}
