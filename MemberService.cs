using AutoMapper.Execution;
using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace InsuranceClaimsAPI.Services
{
    public class MemberService : IMemberService
    {
        private readonly ApplicationDbContext? _context;
        private readonly ICurrentUserService _currentUser;

        public MemberService(ApplicationDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }
        public async Task<MemberCardDto> GetMemberCardByIdAsync(int memberId)
        {
            var result = await (
                from m in _context.Member
                join c in _context.Codes
                    on m.RelationshipTypeID equals c.CodeID into relGroup
                from rel in relGroup.DefaultIfEmpty()
                where m.MemberID == memberId
                select new MemberCardDto
                {
                    MemberID = m.MemberID,
                    FamilyID = m.FamilyID,
                    FirstName = m.FirstName,
                    LastName = m.LastName,
                    Gender = m.Gender,
                    DOB = m.DOB,
                    MobileNo = m.MobileNo,
                    Relationship = rel.CodeValue ?? string.Empty
                }
            ).FirstOrDefaultAsync();

            return result;
        }


        //member details dropdown
        public async Task<List<FamilyMemberDto>> GetFamilyMembersAsync(int memberId)
        {
            var primaryMember = await _context.Member
                .FirstOrDefaultAsync(m => m.MemberID == memberId && m.IsActive && !m.IsDelete);

            if (primaryMember == null)
                throw new Exception("Member not found.");

            string familyId = primaryMember.FamilyID;

            var members = await _context.Member
                .Where(m => m.FamilyID == familyId && m.IsActive && !m.IsDelete)
                .Include(m => m.RelationshipType)
                .Select(m => new FamilyMemberDto
                {
                    MemberID = m.MemberID,
                    FirstName = m.FirstName,
                    LastName = m.LastName,
                    Relationship = m.RelationshipType != null ? m.RelationshipType.CodeValue : "Unknown"
                })
                .OrderByDescending(m => m.Relationship == "Self") // Optional: keep Self first
                .ThenBy(m => m.FirstName)
                .ToListAsync();

            return members;
        }





        public async Task<List<FamilyInsuranceDTO>> GetMemberInsuranceByMemberID_memberdetailspage(int memberId)
        {
            if (memberId <= 0)
                return new List<FamilyInsuranceDTO>();

            var memberInsuranceList = await _context.MemberInsurance
                .Where(i =>
                    i.IsActive &&
                    i.MemberID == memberId   // ✅ ONLY subscriber
                )
                .Include(m => m.PolicyType)
                .Include(m => m.BenefitType)
                .Include(m => m.Subscriber)
                .Include(m => m.MemberInsEligibility)
                .OrderBy(m => m.PolicyTypeID)
                .Select(u => new
                {
                    u.MemInsID,
                    u.InsFrontImgURL,
                    u.InsBackImgURL,
                    u.PolicyID,
                    u.PolicyTypeID,
                    PolicyType = u.PolicyType.CodeValue,
                    u.BenefitTypeID,
                    BenefitType = u.BenefitType.CodeValue,
                    u.SubscriberID,
                    SubscriberName = u.Subscriber.LastName + " " + u.Subscriber.FirstName,

                    u.DependentsID,
                    u.PayerName,
                    u.MemberInsEligibility,

                    EligibilityStatus = u.MemberInsEligibility != null
                        ? u.MemberInsEligibility.EligibilityStatus
                        : string.Empty,

                    IsInsuranceActive = u.MemberInsEligibility != null &&
                                        u.MemberInsEligibility.IsInsuranceActive,

                    EligibilityChkDate = u.MemberInsEligibility != null
                        ? u.MemberInsEligibility.EligibilityChkDate
                        : (DateTime?)null,

                    PhyCopay = u.MemberInsEligibility != null ? u.MemberInsEligibility.PhyCopay : string.Empty,
                    PhyDeductable = u.MemberInsEligibility != null ? u.MemberInsEligibility.PhyDeductable : string.Empty,
                    PhyCoIns = u.MemberInsEligibility != null ? u.MemberInsEligibility.PhyCoIns : string.Empty,

                    FacCopay = u.MemberInsEligibility != null ? u.MemberInsEligibility.FacCopay : string.Empty,
                    FacDeductable = u.MemberInsEligibility != null ? u.MemberInsEligibility.FacDeductable : string.Empty,
                    FacCoIns = u.MemberInsEligibility != null ? u.MemberInsEligibility.FacCoIns : string.Empty,

                    FamilyDeductable = u.MemberInsEligibility != null ? u.MemberInsEligibility.FamilyDeductable : string.Empty,
                    OOPIndividual = u.MemberInsEligibility != null ? u.MemberInsEligibility.OOPIndividual : string.Empty,
                    OOPFamily = u.MemberInsEligibility != null ? u.MemberInsEligibility.OOPFamily : string.Empty,

                    ActiveDateFrom = u.MemberInsEligibility != null
                        ? u.MemberInsEligibility.InsActiveDateFrom
                        : (DateTime?)null,

                    ActiveDateTo = u.MemberInsEligibility != null
                        ? u.MemberInsEligibility.InsActiveDateTo
                        : (DateTime?)null
                })
                .ToListAsync();

         

            var result = new List<FamilyInsuranceDTO>();

            foreach (var u in memberInsuranceList)
            {
                var dependentIds = string.IsNullOrWhiteSpace(u.DependentsID)
                    ? Array.Empty<string>()
                    : u.DependentsID.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                    .Select(id => id.Trim())
                                    .ToArray();

                string[] dependentNames = Array.Empty<string>();
                if (dependentIds.Length > 0)
                {
                    int[] ids = dependentIds
    .Where(id => int.TryParse(id, out _))
    .Select(int.Parse)
    .Where(id => id != u.SubscriberID) // ✅ EXCLUDE SUBSCRIBER
    .ToArray();


                    dependentNames = await _context.Member
                        .Where(m => ids.Contains(m.MemberID))
                        .Select(m => m.FirstName)
                        .ToArrayAsync();
                }

                result.Add(new FamilyInsuranceDTO
                {
                    MemInsID = u.MemInsID,
                    InsFrontImgURL = u.InsFrontImgURL ?? string.Empty,
                    InsBackImgURL = u.InsBackImgURL ?? string.Empty,
                    PolicyID = u.PolicyID ?? string.Empty,
                    PolicyTypeID = u.PolicyTypeID,
                    PolicyType = u.PolicyType ?? string.Empty,
                    BenefitTypeID = u.BenefitTypeID,
                    BenefitType = u.BenefitType ?? string.Empty,
                    SubscriberID = u.SubscriberID,
                    SubscriberName = u.SubscriberName ?? string.Empty,
                    DependentsID = dependentIds,
                    Dependents = dependentNames,
                    PayerName = u.PayerName ?? string.Empty,

                    ActiveDateFrom = u.ActiveDateFrom,
                    ActiveDateTo = u.ActiveDateTo,
                     Status = GetInsuranceStatus(
        u.ActiveDateFrom,
        u.ActiveDateTo
    ),
                    EligibilityStatus = u.EligibilityStatus ?? string.Empty,

                    EligibilityChkDate = u.EligibilityChkDate,

                    PhyCopay = u.PhyCopay ?? string.Empty,
                    PhyDeductable = u.PhyDeductable ?? string.Empty,
                    PhyCoIns = u.PhyCoIns ?? string.Empty,

                    FacCopay = u.FacCopay ?? string.Empty,
                    FacDeductable = u.FacDeductable ?? string.Empty,
                    FacCoIns = u.FacCoIns ?? string.Empty,

                    FamilyDeductable = u.FamilyDeductable ?? string.Empty,
                    OOPIndividual = u.OOPIndividual ?? string.Empty,
                    OOPFamily = u.OOPFamily ?? string.Empty
                });
            }

            return result;
        }

        private static string GetInsuranceStatus(
    DateTime? activeFrom,
    DateTime? activeTo)
        {
            var today = DateTime.UtcNow.Date;

            if (!activeFrom.HasValue)
                return "Inactive";

            if (activeFrom.Value.Date > today)
                return "Inactive";

            if (activeTo.HasValue && activeTo.Value.Date < today)
                return "Inactive";

            return "Active";
        }

        public async Task<string> UpdateInsuranceAndEligibilityAsync(MemberInsuranceUpdateDTO dto)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            int? currentUserId = _currentUser.UserId;

            try
            {
                // -------------------------------
                // Basic validation (existing)
                // -------------------------------
                if (dto == null || dto.MemInsID <= 0)
                    throw new ArgumentException("Invalid input data.");

                // -------------------------------
                // 🔒 NEW VALIDATION (NO HARD CODING)
                // Block update if used in CLOSED ledger
                // -------------------------------

                int OpenRecordStatusId = await _context.Codes
                    .Where(c =>
                        c.CodeType == "RecordStatus" &&
                        c.CodeValue == "Open" &&
                        c.IsActive &&
                        !c.IsDelete)
                    .Select(c => c.CodeID)
                    .SingleAsync();

                bool isUsedInOpenLedger = await _context.MemberLedgerDetails
                    .Join(
                        _context.MemberLedger,
                        d => d.MemLedID,
                        l => l.MemLedID,
                        (d, l) => new { d, l }
                    )
                    .AnyAsync(x =>
                        x.d.MemInsID == dto.MemInsID &&
                        x.d.IsActive && !x.d.IsDelete &&
                        x.l.IsActive && !x.l.IsDelete &&
                        x.l.RecordStatusID == OpenRecordStatusId
                    );

                if (isUsedInOpenLedger)
                {
                    return "Insurance eligibility update blocked: insurance already used in a OPEN ledger.";
                }

                // -------------------------------
                // Insurance (existing logic)
                // -------------------------------
                var insurance = await _context.MemberInsurance
                    .Include(mi => mi.MemberInsEligibility)
                    .FirstOrDefaultAsync(mi =>
                        mi.MemInsID == dto.MemInsID &&
                        mi.IsActive &&
                        !mi.IsDelete);

                if (insurance == null)
                    throw new Exception("Insurance record not found.");

                if (!string.IsNullOrEmpty(dto.PayerName))
                    insurance.PayerName = dto.PayerName;

                if (!string.IsNullOrEmpty(dto.PolicyID))
                    insurance.PolicyID = dto.PolicyID;

                if (dto.BenefitTypeID.HasValue)
                    insurance.BenefitTypeID = dto.BenefitTypeID.Value;

                if (dto.PolicyTypeID.HasValue)
                    insurance.PolicyTypeID = dto.PolicyTypeID.Value;

                var policyType = await _context.Codes
                    .Where(c =>
                        c.CodeID == insurance.PolicyTypeID &&
                        c.CodeType == "PolicyType")
                    .Select(c => c.CodeValue)
                    .FirstOrDefaultAsync();

                if (string.IsNullOrEmpty(policyType))
                    throw new Exception("Invalid Policy Type.");

                insurance.ModifiedBy = currentUserId;
                insurance.ModifiedDate = DateTime.UtcNow;

                // -------------------------------
                // Eligibility (existing logic)
                // -------------------------------
                var eligibility = await _context.MemberInsEligibility
                    .FirstOrDefaultAsync(x =>
                        x.MemInsID == dto.MemInsID &&
                        x.IsActive &&
                        !x.IsDelete);

                if (eligibility == null)
                {
                    eligibility = new MemberInsEligibility
                    {
                        MemInsID = dto.MemInsID,
                        AddDate = DateTime.UtcNow,
                        AddedBy = currentUserId,
                        IsActive = true,
                        IsDelete = false
                    };
                    await _context.MemberInsEligibility.AddAsync(eligibility);
                }

                if (dto.IsInsuranceActive.HasValue)
                    eligibility.IsInsuranceActive = dto.IsInsuranceActive.Value;

                if (dto.InsActiveDateFrom.HasValue)
                    eligibility.InsActiveDateFrom = dto.InsActiveDateFrom;

                if (dto.InsActiveDateTo.HasValue)
                    eligibility.InsActiveDateTo = dto.InsActiveDateTo;

                eligibility.EligibilityStatus = dto.EligibilityStatus;
                eligibility.EligibilityChkDate = dto.EligibilityChkDate;

                eligibility.PhyCopay = dto.PhyCopay ?? eligibility.PhyCopay;
                eligibility.PhyDeductable = dto.PhyDeductable ?? eligibility.PhyDeductable;
                eligibility.PhyCoIns = dto.PhyCoIns ?? eligibility.PhyCoIns;

                eligibility.FacCopay = dto.FacCopay ?? eligibility.FacCopay;
                eligibility.FacDeductable = dto.FacDeductable ?? eligibility.FacDeductable;
                eligibility.FacCoIns = dto.FacCoIns ?? eligibility.FacCoIns;

                eligibility.FamilyDeductable = dto.FamilyDeductable ?? eligibility.FamilyDeductable;
                eligibility.OOPIndividual = dto.OOPIndividual ?? eligibility.OOPIndividual;
                eligibility.OOPFamily = dto.OOPFamily ?? eligibility.OOPFamily;

                eligibility.ModifiedBy = currentUserId ?? eligibility.ModifiedBy;
                eligibility.ModifiedDate = DateTime.UtcNow;

                // -------------------------------
                // Save & commit (existing)
                // -------------------------------
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return "Insurance and full eligibility details updated successfully.";
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }





    }
}


