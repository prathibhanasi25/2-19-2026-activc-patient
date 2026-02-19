
using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace InsuranceClaimsAPI.Services
{
    public class ChecklistMasterService : IChecklistMasterService
    {
        private readonly ApplicationDbContext _context;
        private readonly ICurrentUserService _currentUserService;

        public ChecklistMasterService(ApplicationDbContext context, ICurrentUserService currentUserService)
        {
            _context = context;
            _currentUserService = currentUserService;
        }

        public async Task<List<ChecklistMaster>> GetAllChecklistMastersAsync()
        {
            return await _context.ChecklistMaster
                .Where(c => !c.IsDelete)
                .OrderBy(c => c.SectionCode)
                .ThenBy(c => c.DisplayOrder)
                .ToListAsync();
        }

        public async Task<ChecklistMaster?> GetChecklistMasterByIdAsync(int id)
        {
            return await _context.ChecklistMaster
                .FirstOrDefaultAsync(c => c.ChecklistMasterID == id && !c.IsDelete);
        }

        public async Task<ChecklistMaster> CreateChecklistMasterAsync(ChecklistMaster checklistMaster)
        {
            checklistMaster.AddDate = DateTime.UtcNow;
            checklistMaster.IsDelete = false;

            _context.ChecklistMaster.Add(checklistMaster);
            await _context.SaveChangesAsync();

            return checklistMaster;
        }

        public async Task<ChecklistMaster> UpdateChecklistMasterAsync(ChecklistMaster checklistMaster)
        {
            var existing = await _context.ChecklistMaster
                .FirstOrDefaultAsync(c => c.ChecklistMasterID == checklistMaster.ChecklistMasterID);

            if (existing == null)
                throw new KeyNotFoundException($"ChecklistMaster with ID {checklistMaster.ChecklistMasterID} not found.");

            existing.ChecklistCode = checklistMaster.ChecklistCode ?? string.Empty;
            existing.ChecklistText = checklistMaster.ChecklistText;
            existing.SectionCode = checklistMaster.SectionCode;
            existing.DisplayOrder = checklistMaster.DisplayOrder;
            existing.IsQuestionableAllowed = checklistMaster.IsQuestionableAllowed;
            existing.IsCommentRequired = checklistMaster.IsCommentRequired;
            existing.IsActive = checklistMaster.IsActive;
          
            existing.ModifiedDate = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            return existing;
        }

        public async Task<bool> DeleteChecklistMasterAsync(int id)
        {
            var checklistMaster = await _context.ChecklistMaster
                .FirstOrDefaultAsync(c => c.ChecklistMasterID == id);

            if (checklistMaster == null)
                return false;

            // Soft delete
            checklistMaster.IsDelete = true;
            checklistMaster.ModifiedDate = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            return true;
        }
    }
}

