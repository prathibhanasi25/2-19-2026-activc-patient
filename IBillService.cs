using InsuranceClaimsAPI.DTO;


namespace InsuranceClaimsAPI.Services
{
    public interface IBillService
    {
       /*Task<BillUploadDTO> UploadBillAsync(BillUploadDTO billDto, string storagePath, HttpRequest request);*/

        Task<IEnumerable<BillDTO>> GetBillsByMemberAsync_updatetags(int memberId, HttpRequest request, string storagePath);
      

       
            Task<BillUpdateResult> UpdateBillTagsAsync(UpdateBillTagsDto dto);

            Task<BillUpdateResult> UpdateBillImageAsync(UpdateBillImageDto dto, string storagePath);

            Task<BillUpdateResult> ToggleBillImportantAsync(int billId);

       // Task<ServiceResult> RotateAsync(RotateBillFileDto dto);
    }

}
