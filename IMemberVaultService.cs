using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using Microsoft.AspNetCore.Http;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace InsuranceClaimsAPI.Services
{
    public interface IMemberVaultService
    {
        Task<MergeResult> MergeBillsAsync(
        int memberId,
        int documentTypeId,
        List<int> billIds,
        string billStoragePath,
        string memberVaultStoragePath,
        HttpRequest request);

        Task<IEnumerable<MemberVaultDTO>> GetEnvelopeByMemberIDAsync(int memberId, HttpRequest request, string storagePath);
        
        Task<MemberVault> GetMemberVaultByIdAsync(int memVaultID);
        
        Task UpdateMemberVaultAsync(MemberVault memberVault);
    }
}

