using InsuranceClaimsAPI.Models;

namespace InsuranceClaimsAPI.Services
{
    public interface IChecklistMasterService
    {
        Task<List<ChecklistMaster>> GetAllChecklistMastersAsync();
        Task<ChecklistMaster?> GetChecklistMasterByIdAsync(int id);
        Task<ChecklistMaster> CreateChecklistMasterAsync(ChecklistMaster checklistMaster);
        Task<ChecklistMaster> UpdateChecklistMasterAsync(ChecklistMaster checklistMaster);
        Task<bool> DeleteChecklistMasterAsync(int id);
    }
}

