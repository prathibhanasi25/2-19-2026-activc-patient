using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Security.Claims;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;


namespace InsuranceClaimsAPI.Services
{
    public class LedgerService : ILedgerService
    {
        private readonly ApplicationDbContext _context;
        
        private readonly IConfiguration _configuration;
        private readonly ICurrentUserService _currentUser;
        private readonly IEmailService emailService;
        public LedgerService(ApplicationDbContext context, IConfiguration configuration, ICurrentUserService currentUser, IEmailService emailService)
        {
            _context = context;
            _currentUser = currentUser;
            _configuration = configuration;
            this.emailService = emailService;

        }

      
        public async Task<List<PolicyDropDownDtO>> GetPolicyDropdownAsync(int memberId)
        {
            if (memberId <= 0)
                return new List<PolicyDropDownDtO>();

            var today = DateTime.UtcNow.Date;

           
            var rawList = await (
                from mi in _context.MemberInsurance
                join eli in _context.MemberInsEligibility
                    on mi.MemInsID equals eli.MemInsID
                join pt in _context.Codes
                    on mi.PolicyTypeID equals pt.CodeID
                where mi.IsActive
                      && eli.IsInsuranceActive
                      && eli.EligibilityStatus == "Completed"

                      //  coverage validation
                      && eli.InsActiveDateFrom <= today
                      && (eli.InsActiveDateTo == null || eli.InsActiveDateTo >= today)

                      && pt.CodeType == "PolicyType"
                      && pt.IsActive
                      && !pt.IsDelete
                select new
                {
                    mi.MemInsID,
                    mi.PolicyID,
                    mi.MemberID,
                    mi.PolicyTypeID,
                    PolicyTypeName = pt.CodeValue,
                    mi.SubscriberID,
                    mi.DependentsID
                }
            ).ToListAsync();
            var policies = rawList
    .Where(x =>
        x.MemberID == memberId ||              //  OWNER
        x.SubscriberID == memberId ||           // SUBSCRIBER
        (!string.IsNullOrWhiteSpace(x.DependentsID) &&
         x.DependentsID
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim())
            .Contains(memberId.ToString()))
    )
    .OrderBy(x => x.MemberID == memberId ? 0 : 1)
    .Select(x => new PolicyDropDownDtO
    {
        MemInsID = x.MemInsID,
        PolicyTypeID = x.PolicyTypeID,
        PolicyID = $"{x.PolicyTypeName} - {x.PolicyID}"
    })
    .ToList();



            return policies;
        }



        public async Task<bool> UpdateLedgerAsync1(
            UpdateMemberLedgerDto dto,
            CancellationToken ct = default)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            if (dto.MemLedID <= 0) throw new ArgumentException("MemLedID is required.");

            int? currentUserId = _currentUser.UserId;
            var nowUtc = DateTime.UtcNow;

            await using var tx = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                // ======================================================
                // LOAD LEDGER + DETAILS
                // ======================================================
                var ledger = await _context.MemberLedger
                    .Include(l => l.Details)
                    .FirstOrDefaultAsync(
                        l => l.MemLedID == dto.MemLedID && !l.IsDelete,
                        ct);

                if (ledger == null)
                    return false;

                // ======================================================
                // LOAD REQUIRED STAGE CODES
                // ======================================================
                var stageCodes = await _context.Codes
                    .Where(c =>
                        c.CodeType == "Stage" &&
                        (c.CodeValue == "Complete" ||
                         c.CodeValue == "Pending Review"))
                    .ToListAsync(ct);

                int pendingDataExtractionStageId = stageCodes
                    .FirstOrDefault(c => c.CodeValue == "Complete")?.CodeID ?? 0;

                int pendingReviewStageId = stageCodes
                    .FirstOrDefault(c => c.CodeValue == "Pending Review")?.CodeID ?? 0;

                if (pendingDataExtractionStageId == 0 || pendingReviewStageId == 0)
                    throw new InvalidOperationException("Required Stage codes are missing.");

                // ======================================================
                // UPDATE LEDGER (PARENT)
                // ======================================================
                if (dto.IsBillReviewReq.HasValue)
                {
                    ledger.IsBillReviewReq = dto.IsBillReviewReq.Value;

                    if (dto.IsBillReviewReq.Value)
                    {
                        ledger.StageID = pendingReviewStageId;
                        ledger.BillReviewReqDate = dto.BillReviewReqDate ?? nowUtc;
                    }
                    else
                    {
                        ledger.StageID = pendingDataExtractionStageId;
                        ledger.BillReviewReqDate = null;
                    }
                }
                else
                {
                    if (dto.StageID.HasValue && !ledger.IsBillReviewReq)
                        ledger.StageID = dto.StageID.Value;

                    if (dto.BillReviewReqDate.HasValue && ledger.IsBillReviewReq)
                        ledger.BillReviewReqDate = dto.BillReviewReqDate.Value;
                }

                ledger.ModifiedDate = nowUtc;
                ledger.ModifiedBy = currentUserId;

                // ======================================================
                // DETAILS (UPDATE / ADD)
                // ======================================================
                if (dto.Details != null && dto.Details.Any())
                {
                    foreach (var d in dto.Details)
                    {
                        // ---------------- UPDATE EXISTING ----------------
                        if (d.MemLDID > 0)
                        {
                            var existing = ledger.Details
                                .FirstOrDefault(x => x.MemLDID == d.MemLDID && !x.IsDelete);

                            if (existing == null) continue;

                            // 🔒 VISIT TYPE VALIDATION FIX (UPDATE)
                            if (d.VisitTypeID.HasValue)
                            {
                                if (d.VisitTypeID.Value <= 0)
                                    throw new ArgumentException("Valid VisitTypeID is required.");

                                bool visitTypeExists = await _context.Codes.AnyAsync(c =>
                                    c.CodeID == d.VisitTypeID.Value &&
                                    c.CodeType == "VisitType" &&
                                    c.IsActive &&
                                    !c.IsDelete,
                                    ct);

                                if (!visitTypeExists)
                                    throw new ArgumentException("Invalid VisitTypeID.");

                                existing.VisitTypeID = d.VisitTypeID.Value;
                            }

                            if (d.MemVaultID.HasValue) existing.MemVaultID = d.MemVaultID.Value;
                            if (d.MemInsID.HasValue) existing.MemInsID = d.MemInsID.Value;
                            if (d.CPTs != null) existing.CPTs = d.CPTs;
                            if (d.ProviderTypeID.HasValue) existing.ProviderTypeID = d.ProviderTypeID.Value;

                            if (d.BilledAmt.HasValue) existing.BilledAmt = d.BilledAmt;
                            if (d.AllowedAmt.HasValue) existing.AllowedAmt = d.AllowedAmt;
                            if (d.Deductible.HasValue) existing.Deductible = d.Deductible;
                            if (d.Copay.HasValue) existing.Copay = d.Copay;
                            if (d.CoIns.HasValue) existing.CoIns = d.CoIns;
                            if (d.PatResponsibility.HasValue) existing.PatResponsibility = d.PatResponsibility;
                            if (d.InsPaidAmt.HasValue) existing.InsPaidAmt = d.InsPaidAmt;
                            if (d.PatOwe.HasValue) existing.PatOwe = d.PatOwe;
                           // if (d.PatPaidAmt.HasValue) existing.PatPaidAmt = d.PatPaidAmt;
                            if (d.InsAdjAmt.HasValue) existing.InsAdjAmt = d.InsAdjAmt;

                            if (!string.IsNullOrWhiteSpace(d.ClaimNo)) existing.ClaimNo = d.ClaimNo.Trim();
                            if (d.DOS.HasValue) existing.DOS = d.DOS.Value;
                            if (!string.IsNullOrWhiteSpace(d.ProviderName)) existing.ProviderName = d.ProviderName.Trim();
                            if (!string.IsNullOrWhiteSpace(d.ProviderAddress)) existing.ProviderAddress = d.ProviderAddress.Trim();
                            if (!string.IsNullOrWhiteSpace(d.ProviderPhone)) existing.ProviderPhone = d.ProviderPhone.Trim();

                            if (d.ReviewComments != null) existing.ReviewComments = d.ReviewComments;
                            if (d.AdditionalNotes != null) existing.AdditionalNotes = d.AdditionalNotes;
                            if (d.IsDuplicate.HasValue) existing.IsDuplicate = d.IsDuplicate.Value;

                            existing.ModifiedDate = nowUtc;
                            existing.ModifiedBy = currentUserId;
                        }
                        // ---------------- ADD NEW ----------------
                        else
                        {
                            // 🔒 VISIT TYPE VALIDATION FIX (ADD)
                            if (!d.VisitTypeID.HasValue || d.VisitTypeID.Value <= 0)
                                throw new ArgumentException("VisitTypeID is required.");

                            bool visitTypeExists = await _context.Codes.AnyAsync(c =>
                                c.CodeID == d.VisitTypeID.Value &&
                                c.CodeType == "VisitType" &&
                                c.IsActive &&
                                !c.IsDelete,
                                ct);

                            if (!visitTypeExists)
                                throw new ArgumentException("Invalid VisitTypeID.");

                            if (!d.ProviderTypeID.HasValue)
                                throw new ArgumentException("ProviderTypeID is required.");

                            if (string.IsNullOrWhiteSpace(d.ProviderName))
                                throw new ArgumentException("ProviderName is required.");

                            if (string.IsNullOrWhiteSpace(d.ProviderPhone))
                                throw new ArgumentException("ProviderPhone is required.");

                            if (!d.DOS.HasValue)
                                throw new ArgumentException("DOS is required.");

                            if (string.IsNullOrWhiteSpace(d.ClaimNo))
                                throw new ArgumentException("ClaimNo is required.");

                            var add = new MemberLedgerDetails
                            {
                                MemLedID = ledger.MemLedID,
                                MemberID = ledger.MemberID,
                                MemInsID = d.MemInsID.Value,
                                VisitTypeID = d.VisitTypeID.Value,

                                ClaimNo = d.ClaimNo.Trim(),
                                DOS = d.DOS.Value,
                                ProviderName = d.ProviderName.Trim(),
                                ProviderAddress = d.ProviderAddress?.Trim(),
                                ProviderPhone = d.ProviderPhone.Trim(),

                                MemVaultID = d.MemVaultID ?? 0,
                                CPTs = d.CPTs ?? string.Empty,
                                ProviderTypeID = d.ProviderTypeID.Value,

                                BilledAmt = d.BilledAmt,
                                AllowedAmt = d.AllowedAmt,
                                Deductible = d.Deductible,
                                Copay = d.Copay,
                                CoIns = d.CoIns,
                                PatResponsibility = d.PatResponsibility,
                                InsPaidAmt = d.InsPaidAmt,
                                PatOwe = d.PatOwe,
                               // PatPaidAmt = d.PatPaidAmt,
                                InsAdjAmt = d.InsAdjAmt,

                                ReviewComments = d.ReviewComments,
                                AdditionalNotes = d.AdditionalNotes,
                                IsDuplicate = d.IsDuplicate ?? false,

                                AddDate = nowUtc,
                                AddedBy = currentUserId,
                                IsActive = true,
                                IsDelete = false
                            };

                            _context.MemberLedgerDetails.Add(add);
                        }
                    }
                }

                // ======================================================
                // SOFT DELETE REMOVED DETAILS
                // ======================================================
                var dtoDetailIds = dto.Details?
                    .Where(x => x.MemLDID > 0)
                    .Select(x => x.MemLDID)
                    .ToHashSet() ?? new HashSet<int>();

                foreach (var existing in ledger.Details.Where(x => x.MemLDID > 0))
                {
                    if (!dtoDetailIds.Contains(existing.MemLDID))
                    {
                        existing.IsActive = false;
                        existing.IsDelete = true;
                        existing.ModifiedDate = nowUtc;
                        existing.ModifiedBy = currentUserId;
                    }
                }

                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }

        public async Task<bool> UpdateLedgerAsync(
            UpdateMemberLedgerDto dto,
            CancellationToken ct = default)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            if (dto.MemLedID <= 0)
                throw new ArgumentException("MemLedID is required.");

            int? currentUserId = _currentUser.UserId;
            var nowUtc = DateTime.UtcNow;

            await using var tx = await _context.Database.BeginTransactionAsync(ct);

            try
            {
                // ======================================================
                // LOAD LEDGER + DETAILS
                // ======================================================
                var ledger = await _context.MemberLedger
                    .Include(l => l.Details)
                    .FirstOrDefaultAsync(
                        l => l.MemLedID == dto.MemLedID && !l.IsDelete,
                        ct);

                if (ledger == null)
                    return false;

                // ======================================================
                // LOAD REQUIRED CODES (SAFE)
                // ======================================================
                var codes = await _context.Codes
                    .Where(c =>
                        (c.CodeType == "Stage" &&
                            (c.CodeValue == "Pending Review" ||
                             c.CodeValue == "Ledger" ||
                             c.CodeValue == "Pending")) ||

                        (c.CodeType == "RecordStatus" &&
                            (c.CodeValue == "Open" ||
                             c.CodeValue == "Close"))
                    )
                    .ToListAsync(ct);

                int pendingReviewStageId = codes
                    .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Pending Review")
                    ?.CodeID ?? throw new Exception("Stage Pending Review not found");

                int ledgerStageId = codes
                    .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Ledger")
                    ?.CodeID ?? throw new Exception("Stage Ledger not found");

                int pendingStageId = codes
                    .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Pending")
                    ?.CodeID ?? throw new Exception("Stage Pending not found");

                int openStatusId = codes
                    .FirstOrDefault(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open")
                    ?.CodeID ?? throw new Exception("RecordStatus Open not found");

                int closeStatusId = codes
                    .FirstOrDefault(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close")
                    ?.CodeID ?? throw new Exception("RecordStatus Close not found");

                // ======================================================
                // APPLY BUSINESS RULES
                // ======================================================

                if (dto.IsBillReviewReq == true)
                {
                    ledger.StageID = pendingReviewStageId;
                    ledger.RecordStatusID = openStatusId;
                    ledger.IsBillReviewReq = true;
                    ledger.BillReviewReqDate = dto.BillReviewReqDate ?? nowUtc;
                }
                else if (dto.IsCloseFlag == true)
                {
                    ledger.StageID = ledgerStageId;
                    ledger.RecordStatusID = closeStatusId;
                    ledger.IsBillReviewReq = false;
                    ledger.BillReviewReqDate = null;
                }
                else
                {
                    ledger.StageID = pendingStageId;
                    ledger.RecordStatusID = openStatusId;
                    ledger.IsBillReviewReq = false;
                    ledger.BillReviewReqDate = null;
                }

                ledger.ModifiedDate = nowUtc;
                ledger.ModifiedBy = currentUserId;

                // ======================================================
                // UPDATE / ADD DETAILS
                // ======================================================

                if (dto.Details != null && dto.Details.Any())
                {
                    foreach (var d in dto.Details)
                    {
                        // ---------------- UPDATE EXISTING ----------------
                        if (d.MemLDID > 0)
                        {
                            var existing = ledger.Details
                                .FirstOrDefault(x => x.MemLDID == d.MemLDID && !x.IsDelete);

                            if (existing == null)
                                continue;

                            existing.VisitTypeID = d.VisitTypeID ?? existing.VisitTypeID;
                            existing.MemInsID = d.MemInsID ?? existing.MemInsID;
                            existing.MemVaultID = d.MemVaultID ?? existing.MemVaultID;
                            existing.ProviderTypeID = d.ProviderTypeID ?? existing.ProviderTypeID;

                            existing.ClaimNo = d.ClaimNo?.Trim() ?? existing.ClaimNo;
                            existing.ProviderName = d.ProviderName?.Trim() ?? existing.ProviderName;
                            existing.ProviderAddress = d.ProviderAddress?.Trim();
                            existing.ProviderPhone = d.ProviderPhone?.Trim();
                            existing.CPTs = d.CPTs ?? existing.CPTs;
                            existing.DOS = d.DOS ?? existing.DOS;

                            existing.BilledAmt = d.BilledAmt ?? existing.BilledAmt;
                            existing.AllowedAmt = d.AllowedAmt ?? existing.AllowedAmt;
                            existing.Deductible = d.Deductible ?? existing.Deductible;
                            existing.Copay = d.Copay ?? existing.Copay;
                            existing.CoIns = d.CoIns ?? existing.CoIns;
                            existing.PatResponsibility = d.PatResponsibility ?? existing.PatResponsibility;
                            existing.InsPaidAmt = d.InsPaidAmt ?? existing.InsPaidAmt;
                            existing.PatOwe = d.PatOwe ?? existing.PatOwe;
                            existing.InsAdjAmt = d.InsAdjAmt ?? existing.InsAdjAmt;

                            existing.ReviewComments = d.ReviewComments;
                            existing.AdditionalNotes = d.AdditionalNotes;
                            existing.IsDuplicate = d.IsDuplicate ?? existing.IsDuplicate;

                            existing.ModifiedDate = nowUtc;
                            existing.ModifiedBy = currentUserId;
                        }
                        // ---------------- ADD NEW ----------------
                        else
                        {
                            if (!d.VisitTypeID.HasValue)
                                throw new ArgumentException("VisitTypeID is required.");

                            var newDetail = new MemberLedgerDetails
                            {
                                MemLedID = ledger.MemLedID,
                                MemberID = ledger.MemberID,
                                VisitTypeID = d.VisitTypeID.Value,
                                MemInsID = d.MemInsID ?? 0,
                                MemVaultID = d.MemVaultID ?? 0,
                                ProviderTypeID = d.ProviderTypeID ?? 0,

                                ClaimNo = d.ClaimNo?.Trim(),
                                ProviderName = d.ProviderName?.Trim(),
                                ProviderAddress = d.ProviderAddress?.Trim(),
                                ProviderPhone = d.ProviderPhone?.Trim(),
                                CPTs = d.CPTs,
                                DOS = d.DOS,

                                BilledAmt = d.BilledAmt,
                                AllowedAmt = d.AllowedAmt,
                                Deductible = d.Deductible,
                                Copay = d.Copay,
                                CoIns = d.CoIns,
                                PatResponsibility = d.PatResponsibility,
                                InsPaidAmt = d.InsPaidAmt,
                                PatOwe = d.PatOwe,
                                InsAdjAmt = d.InsAdjAmt,

                                ReviewComments = d.ReviewComments,
                                AdditionalNotes = d.AdditionalNotes,
                                IsDuplicate = d.IsDuplicate ?? false,

                                AddDate = nowUtc,
                                AddedBy = currentUserId,
                                IsActive = true,
                                IsDelete = false
                            };

                            _context.MemberLedgerDetails.Add(newDetail);
                        }
                    }
                }

                // ======================================================
                // SOFT DELETE REMOVED DETAILS
                // ======================================================

                var dtoIds = dto.Details?
                    .Where(x => x.MemLDID > 0)
                    .Select(x => x.MemLDID)
                    .ToHashSet() ?? new HashSet<int>();

                foreach (var existing in ledger.Details)
                {
                    if (existing.MemLDID > 0 && !dtoIds.Contains(existing.MemLDID))
                    {
                        existing.IsActive = false;
                        existing.IsDelete = true;
                        existing.ModifiedDate = nowUtc;
                        existing.ModifiedBy = currentUserId;
                    }
                }

                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                return true;
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }




        public async Task<IEnumerable<MemberVaultDTO>> GetEnvelopeByMemberIDAsync(
     int memberId,
     int? documentTypeId,  // optional filter
     HttpRequest request,
     string storagePath)
        {
            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

            var query = from b in _context.MemberVault
                        where b.MemberID == memberId && !b.IsDelete
                              && (!documentTypeId.HasValue || b.DocumentTypeID == documentTypeId.Value)
                        join c in _context.Codes on b.DocumentTypeID equals c.CodeID into gj
                        from c in gj.DefaultIfEmpty()
                        orderby b.AddDate descending
                        select new MemberVaultDTO
                        {
                            MemVaultID = b.MemVaultID,
                            MemberID = b.MemberID,
                            DocumentTypeID = b.DocumentTypeID,
                            DocumentTypeName = c != null ? c.CodeValue : string.Empty,
                            DocumentURL = string.IsNullOrWhiteSpace(b.DocumentURL)
                                          ? null
                                          : $"{baseUrl}/api/Ledger/Envelope/{Uri.EscapeDataString(b.DocumentURL)}",
                            AddDate = b.AddDate,
                            ModifiedDate = b.ModifiedDate,
                            IsActive = b.IsActive,
                            Message = "Documents fetched successfully",
                            Status = "Success"
                        };

            return await query.ToListAsync();
        }


      

        public async Task<List<GetLedgerDto>> GetLedgersByMemberIdAsync(LedgerFilterDto filter)
        {
            var query = _context.MemberLedger
                .Where(l => l.MemberID == filter.MemberId && !l.IsDelete)
                .AsQueryable();

            //  FILTER BY DETAILS.DOS (correct source)
            if (filter.FromDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS >= filter.FromDate.Value));
            }

            if (filter.ToDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS <= filter.ToDate.Value));
            }

            //  RECORD STATUS
            if (filter.RecordStatusID.HasValue)
                query = query.Where(l => l.RecordStatusID == filter.RecordStatusID.Value);

            //  STAGE
            if (filter.StageId.HasValue)
                query = query.Where(l => l.StageID == filter.StageId.Value);

#pragma warning disable CS8629
            var ledgers = await query
                .Select(l => new GetLedgerDto
                {
                    MemLedID = l.MemLedID,
                    MemberID = l.MemberID,
                   

                    RecordStatusID = l.RecordStatusID,
                    RecordStatus = l.RecordStatus != null ? l.RecordStatus.CodeValue : string.Empty,

                    StageID = (int)l.StageID,
                    Stage = l.Stage != null ? l.Stage.CodeValue : string.Empty,

                    CaseID = l.CaseID ?? string.Empty,
                    IsBillReviewReq = l.IsBillReviewReq,
                    BillReviewReqDate = l.BillReviewReqDate,

                    //  DETAILS
                    Details = l.Details
                        .Where(d => d.IsActive && !d.IsDelete)
                        .Select(d => new GetLedgerDetailDto
                        {
                            MemLDID = d.MemLDID,
                            MemLedID = d.MemLedID,
                            MemVaultID = d.MemVaultID,

                            ClaimNo = d.ClaimNo ?? string.Empty,
                            DOS = d.DOS,
                            ProviderName = d.ProviderName ?? string.Empty,
                            ProviderAddress = d.ProviderAddress ?? string.Empty,
                            ProviderPhone = d.ProviderPhone ?? string.Empty,

                            CPTs = d.CPTs ?? string.Empty,
                            ProviderTypeID = d.ProviderTypeID,

                            BilledAmt = d.BilledAmt,
                            AllowedAmt = d.AllowedAmt,
                            Deductible = d.Deductible,
                            Copay = d.Copay,
                            CoIns = d.CoIns,
                            PatResponsibility = d.PatResponsibility,
                            InsPaidAmt = d.InsPaidAmt,
                            PatOwe = d.PatOwe,
                            //PatPaidAmt = d.PatPaidAmt,

                            ReviewComments = d.ReviewComments ?? string.Empty,
                            AdditionalNotes = d.AdditionalNotes ?? string.Empty
                        })
                        .ToList(),

                    
                    CPTsList = string.Join(",",
                        l.Details
                            .Where(d => d.IsActive && !d.IsDelete && !string.IsNullOrEmpty(d.CPTs))
                            .Select(d => d.CPTs))
                })
                .ToListAsync();
#pragma warning restore CS8629

            return ledgers;
        }


        public async Task<List<GetMemberLedgerDetailDto_sub>>
     GetDetailsByMemLedIdAsync_sub(int memLedId, HttpRequest request)
        {
            if (memLedId <= 0)
                return new List<GetMemberLedgerDetailDto_sub>();

            string baseUrl = $"{request.Scheme}://{request.Host}";

            var details = await (
                from d in _context.MemberLedgerDetails.AsNoTracking()

                    // 🔹 MemberInsurance → PolicyID
                join mi in _context.MemberInsurance
                    on d.MemInsID equals mi.MemInsID into miJoin
                from mi in miJoin.DefaultIfEmpty()

                    // 🔹 MemberVault → Document
                join v in _context.MemberVault
                    on d.MemVaultID equals v.MemVaultID into vaultJoin
                from v in vaultJoin.DefaultIfEmpty()

                    // 🔹 Document Type
                join docType in _context.Codes
                    on v.DocumentTypeID equals docType.CodeID into docJoin
                from docType in docJoin.DefaultIfEmpty()

                    // 🔹 Visit Type
                join visit in _context.Codes
                    on d.VisitTypeID equals visit.CodeID into visitJoin
                from visit in visitJoin.DefaultIfEmpty()

                where d.MemLedID == memLedId
                      && !d.IsDelete
                      && !d.IsDuplicate

                orderby d.MemLDID

                select new GetMemberLedgerDetailDto_sub
                {
                    MemLDID = d.MemLDID,
                    MemLedID = d.MemLedID,
                    MemberID = d.MemberID,
                    MemInsID = d.MemInsID,
                    MemVaultID = d.MemVaultID,

                    // ✅ Policy
                    policyID = mi != null ? mi.PolicyID : null,

                    // ✅ Visit Type
                    VisitTypeID = d.VisitTypeID,
                    VisitTypeName = visit != null ? visit.CodeValue : null,

                    // ✅ Document
                    DocumentTypeID = v != null ? v.DocumentTypeID : null,
                    DocumentTypeName = docType != null ? docType.CodeValue : null,
                    DocumentURL =
                        v != null && !string.IsNullOrEmpty(v.DocumentURL)
                            ? $"{baseUrl}/api/Ledger/Envelope/{v.DocumentURL}"
                            : null,

                    ClaimNo = d.ClaimNo ?? string.Empty,
                    DOS = d.DOS,

                    ProviderName = d.ProviderName ?? string.Empty,
                    ProviderAddress = d.ProviderAddress ?? string.Empty,
                    ProviderPhone = d.ProviderPhone ?? string.Empty,

                    CPTs = d.CPTs ?? string.Empty,
                    ProviderTypeID = d.ProviderTypeID,

                    BilledAmt = d.BilledAmt,
                    AllowedAmt = d.AllowedAmt,
                    Deductible = d.Deductible,
                    Copay = d.Copay,
                    CoIns = d.CoIns,
                    PatResponsibility = d.PatResponsibility,
                    InsPaidAmt = d.InsPaidAmt,
                    InsAdjAmt = d.InsAdjAmt,
                    PatOwe = d.PatOwe,
                   // PatPaidAmt = d.PatPaidAmt,

                    ReviewComments = d.ReviewComments ?? string.Empty,
                    AdditionalNotes = d.AdditionalNotes ?? string.Empty,

                    AddDate = d.AddDate,
                    ModifiedDate = d.ModifiedDate,
                    AddedBy = d.AddedBy,
                    ModifiedBy = d.ModifiedBy
                }
            ).ToListAsync();

            return details;
        }







        public async Task<bool> DeleteLedgerDetailAsync(int memLDID)
        {
            int? currentUserId = _currentUser.UserId;

            if (memLDID <= 0)
                throw new ArgumentException("Invalid MemLDID");

            var detail = await _context.MemberLedgerDetails
                .FirstOrDefaultAsync(x => x.MemLDID == memLDID && !x.IsDelete);

            if (detail == null)
                return false;

            // 🔒 Soft delete
            detail.IsDelete = true;
            detail.IsActive = false;
            detail.ModifiedDate = DateTime.UtcNow;
            detail.ModifiedBy = currentUserId;

            await _context.SaveChangesAsync();
            return true;
        }






        

        public async Task<List<GetLedgerDto>> GetPendingBillReviewLedgersAsync(LedgerFilterDto filter)
        {
            // ---------------- Resolve Codes ----------------
            var codes = await _context.Codes
                .Where(c =>
                    (c.CodeType == "Stage" &&
                        (c.CodeValue == "Pending Review" ||
                         c.CodeValue == "ScoreCard" ||
                         c.CodeValue == "Complex")) ||
                    (c.CodeType == "RecordStatus" &&
                        (c.CodeValue == "New" ||
                         c.CodeValue == "Close" ||   // ⭐ NEW
                         c.CodeValue == "Open"))     // ⭐ NEW
                )
                .ToListAsync();

            // ---------------- Stage IDs ----------------
            var stageIds = codes
                .Where(c => c.CodeType == "Stage")
                .Select(c => c.CodeID)
                .ToList();

            var scoreCardStageId = codes
                .First(c => c.CodeType == "Stage" && c.CodeValue == "ScoreCard")
                .CodeID;

            // ---------------- RecordStatus IDs ----------------
            var newStatusId = codes
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "New")
                .CodeID;

            var closeStatusId = codes
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close")
                .CodeID;

            var openStatusId = codes                      // ⭐ NEW
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open")
                .CodeID;

            // ---------------- BASE QUERY ----------------
            var query = _context.MemberLedger
                .Where(l =>
                    l.IsActive &&
                    !l.IsDelete &&

                    // Bill Review Conditions
                    l.IsMemPaidForBR == true &&
                    l.IsMemAcceptedBR == true &&

                    // Allowed stages
                    l.StageID.HasValue &&
                    stageIds.Contains(l.StageID.Value) &&

                    // ⭐ FINAL RecordStatus Logic
                    (
                        l.RecordStatusID == newStatusId ||

                        (l.StageID == scoreCardStageId &&
                         (l.RecordStatusID == closeStatusId ||
                          l.RecordStatusID == openStatusId))
                    )
                )
                .AsQueryable();

            // ---------------- OPTIONAL FILTERS ----------------
            if (filter.MemberId > 0)
                query = query.Where(l => l.MemberID == filter.MemberId);

            if (filter.StageId.HasValue)
                query = query.Where(l => l.StageID == filter.StageId.Value);

            // ---------------- DATE FILTER (DETAILS.DOS) ----------------
            if (filter.FromDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS >= filter.FromDate.Value));
            }

            if (filter.ToDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS <= filter.ToDate.Value));
            }

#pragma warning disable CS8629
            var ledgers = await query
                .Select(l => new GetLedgerDto
                {
                    MemLedID = l.MemLedID,
                    MemberID = l.MemberID,

                    RecordStatusID = l.RecordStatusID,
                    RecordStatus = l.RecordStatus != null
                        ? l.RecordStatus.CodeValue
                        : string.Empty,

                    StageID = l.StageID.Value,
                    Stage = l.Stage != null
                        ? l.Stage.CodeValue
                        : string.Empty,

                    CaseID = l.CaseID ?? string.Empty,
                    IsBillReviewReq = l.IsBillReviewReq,
                    
                    BillReviewReqDate = l.BillReviewReqDate,
                    IsMemAcceptedBR=l.IsMemAcceptedBR,
                    Details = l.Details
                        .Where(d => d.IsActive && !d.IsDelete)
                        .Select(d => new GetLedgerDetailDto
                        {
                            MemLDID = d.MemLDID,
                            MemLedID = d.MemLedID,
                            MemVaultID = d.MemVaultID,
                            ClaimNo = d.ClaimNo ?? string.Empty,
                            DOS = d.DOS,
                            ProviderName = d.ProviderName ?? string.Empty,
                            ProviderAddress = d.ProviderAddress ?? string.Empty,
                            ProviderPhone = d.ProviderPhone ?? string.Empty,
                            CPTs = d.CPTs ?? string.Empty,
                            ProviderTypeID = d.ProviderTypeID,
                            BilledAmt = d.BilledAmt,
                            AllowedAmt = d.AllowedAmt,
                            Deductible = d.Deductible,
                            Copay = d.Copay,
                            CoIns = d.CoIns,
                            PatResponsibility = d.PatResponsibility,
                            InsPaidAmt = d.InsPaidAmt,
                            PatOwe = d.PatOwe,
                            //PatPaidAmt = d.PatPaidAmt,
                            ReviewComments = d.ReviewComments ?? string.Empty,
                            AdditionalNotes = d.AdditionalNotes ?? string.Empty
                        })
                        .ToList(),

                    CPTsList = string.Join(",",
                        l.Details
                            .Where(d => d.IsActive && !d.IsDelete && !string.IsNullOrEmpty(d.CPTs))
                            .Select(d => d.CPTs))
                })
                .ToListAsync();
#pragma warning restore CS8629

            return ledgers;
        }


        public async Task<IEnumerable<LedgerAttachedDocumentDTO>>
   GetLedgerAttachedDocumentsAsync(
       int ledgerId,
       HttpRequest request)
        {
            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

            // ----------------------------------------------------
            // STEP 1: Fetch ledger-detail + vault data (SQL-safe)
            // ----------------------------------------------------
            var rawRows = await (
                from d in _context.MemberLedgerDetails
                join v in _context.MemberVault
                    on d.MemVaultID equals v.MemVaultID
                join c in _context.Codes
                    on v.DocumentTypeID equals c.CodeID into codeJoin
                from c in codeJoin.DefaultIfEmpty()
                where d.MemLedID == ledgerId
                      && !d.IsDelete
                      && !v.IsDelete
                select new
                {
                    d.MemVaultID,
                    d.MemLedID,
                    v.MemberID,
                    v.DocumentTypeID,
                    DocumentTypeName = c != null ? c.CodeValue : string.Empty,
                    v.DocumentURL,
                    v.AddDate,
                    d.DOS,
                    d.ClaimNo,
                    d.ProviderName
                }
            ).ToListAsync(); // 🔑 MATERIALIZE HERE

            // ----------------------------------------------------
            // STEP 2: Deduplicate by MemVaultID (IN MEMORY)
            // ----------------------------------------------------
            var result = rawRows
                .GroupBy(x => x.MemVaultID)
                .Select(g => g
                    .OrderByDescending(x => x.AddDate)
                    .First())
                .OrderByDescending(x => x.AddDate)
                .Select(x => new LedgerAttachedDocumentDTO
                {
                    MemVaultID = x.MemVaultID,
                    MemLedID = x.MemLedID,
                    MemberID = x.MemberID,

                    DocumentTypeID = x.DocumentTypeID,
                    DocumentTypeName = x.DocumentTypeName,

                    DocumentURL = string.IsNullOrWhiteSpace(x.DocumentURL)
                        ? null
                        : $"{baseUrl}/api/Ledger/Envelope/{Uri.EscapeDataString(x.DocumentURL)}",

                    AddDate = x.AddDate,
                    DateOfService = x.DOS,
                    ClaimNo = x.ClaimNo,
                    ProviderName = x.ProviderName,

                    Status = "Success",
                    Message = "Ledger documents fetched successfully"
                })
                .ToList();

            return result;
        }


        public async Task<int> AddLedgerAsync1(CreateMemberLedgerDto dto)
        {
            int? currentUserId = _currentUser.UserId;

            if (dto.MemLedID != 0)
                throw new ArgumentException(
                    "Cannot use AddLedgerAsync to update an existing record. MemLedID must be 0 for new creations.",
                    nameof(dto.MemLedID)
                );

            var nowUtc = DateTime.UtcNow;

            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // ----------------------------------------------------
                // Load required Codes in ONE query
                // ----------------------------------------------------
                var codes = await _context.Codes
    .Where(c =>
        (c.CodeType == "RecordStatus" && c.CodeValue == "Open") ||
        (c.CodeType == "RecordStatus" && c.CodeValue == "Close") || // ✅ ADD THIS
        (c.CodeType == "Stage" && c.CodeValue == "Complete") ||
        (c.CodeType == "Stage" && c.CodeValue == "Pending Review"))
    .ToListAsync();


                int openRecordStatusId = codes
                    .FirstOrDefault(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open")
                    ?.CodeID ?? throw new InvalidOperationException("Code not found: RecordStatus = Open");

                int closeRecordStatusId = codes
                   .FirstOrDefault(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close")
                   ?.CodeID ?? throw new InvalidOperationException("Code not found: RecordStatus = Close");

                int pendingDataExtractionStageId = codes
                    .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Complete")
                    ?.CodeID ?? throw new InvalidOperationException("Code not found: Stage = Complete");

                int pendingReviewStageId = codes
                    .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Pending Review")
                    ?.CodeID ?? throw new InvalidOperationException("Code not found: Stage = Pending Review");


                // ----------------------------------------------------
                // Create Ledger (Parent)
                // ----------------------------------------------------
                var ledger = new MemberLedger
                {
                    MemberID = dto.MemberID,
                    IsBillReviewReq = dto.IsBillReviewReq ?? false,
                    RecordStatusID = dto.IsBillReviewReq == true
        ? openRecordStatusId
        : closeRecordStatusId,



                    BillReviewReqDate = dto.IsBillReviewReq == true
        ? (dto.BillReviewReqDate ?? nowUtc)
        : null,




                    StageID = dto.IsBillReviewReq == true
        ? pendingReviewStageId
        : pendingDataExtractionStageId,



                    AddDate = nowUtc,
                    AddedBy = currentUserId,
                    IsActive = true,
                    IsDelete = false
                };

                _context.MemberLedger.Add(ledger);
                await _context.SaveChangesAsync(); // MemLedID generated

                // ----------------------------------------------------
                // Generate CaseID
                // ----------------------------------------------------
                ledger.CaseID = $"BR-{ledger.MemLedID:D5}";
                await _context.SaveChangesAsync();

                // ----------------------------------------------------
                // Create Ledger Details (LINE LEVEL)
                // ----------------------------------------------------
                if (dto.Details != null && dto.Details.Any())
                {
                    foreach (var detailDto in dto.Details)
                    {
                        if (string.IsNullOrWhiteSpace(detailDto.ProviderName))
                            throw new ArgumentException("ProviderName is required for each ledger detail.");

                        var detail = new MemberLedgerDetails
                        {
                            MemLedID = ledger.MemLedID,
                            MemberID = dto.MemberID,
                            MemInsID = detailDto.MemInsID,
                            VisitTypeID = detailDto.VisitTypeID ?? 0,
                            MemVaultID = detailDto.MemVaultID ?? 0,
                            CPTs = detailDto.CPTs,
                            ProviderTypeID = detailDto.ProviderTypeID ?? 0,

                            // 💰 Financials
                            BilledAmt = detailDto.BilledAmt,
                            AllowedAmt = detailDto.AllowedAmt,
                            Deductible = detailDto.Deductible,
                            Copay = detailDto.Copay,
                            CoIns = detailDto.CoIns,
                            PatResponsibility = detailDto.PatResponsibility,
                            InsPaidAmt = detailDto.InsPaidAmt,
                            PatOwe = detailDto.PatOwe,
                            //PatPaidAmt = detailDto.PatPaidAmt,
                            InsAdjAmt = detailDto.InsAdjAmt,

                            // 🧾 Line-level Claim / Provider
                            ClaimNo = detailDto.ClaimNo,
                            DOS = detailDto.DOS ?? nowUtc,
                            ProviderName = detailDto.ProviderName,
                            ProviderAddress = detailDto.ProviderAddress,
                            ProviderPhone = detailDto.ProviderPhone,

                            ReviewComments = detailDto.ReviewComments,
                            AdditionalNotes = detailDto.AdditionalNotes,

                            AddDate = nowUtc,
                            AddedBy = currentUserId,
                            IsActive = true,
                            IsDelete = false,
                            IsDuplicate = detailDto.IsDuplicate ?? false
                        };

                        _context.MemberLedgerDetails.Add(detail);
                    }

                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                return ledger.MemLedID;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }


        public async Task<int> AddLedgerAsync(CreateMemberLedgerDto dto)
        {
            int? currentUserId = _currentUser.UserId;

            if (dto.MemLedID != 0)
                throw new ArgumentException(
                    "MemLedID must be 0 for new ledger creation.",
                    nameof(dto.MemLedID));

            var nowUtc = DateTime.UtcNow;

            await using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                // ----------------------------------------------------
                // 🔹 1. Load Required Codes (Single DB Call)
                // ----------------------------------------------------
                var codes = await _context.Codes
      .Where(c =>
          (c.CodeType == "RecordStatus" &&
              (c.CodeValue == "Open" || c.CodeValue == "Close")) ||

          (c.CodeType == "Stage" &&
              (c.CodeValue == "Pending Review" ||
               c.CodeValue == "Complete" ||
               c.CodeValue == "Ledger" ||
               c.CodeValue == "Pending"))
      )
      .ToListAsync();


                int openStatusId = codes
                    .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open").CodeID;

                int closeStatusId = codes
                    .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close").CodeID;

                int pendingReviewStageId = codes
                    .First(c => c.CodeType == "Stage" && c.CodeValue == "Pending Review").CodeID;

                int PendingStageId = codes
                    .First(c => c.CodeType == "Stage" && c.CodeValue == "Pending").CodeID;

                int ledgerStageId = codes
     .FirstOrDefault(c => c.CodeType == "Stage" && c.CodeValue == "Ledger")
     ?.CodeID ?? throw new InvalidOperationException("Stage = Ledger not found");


                // ----------------------------------------------------
                // 🔹 2. Apply Business Rules
                // ----------------------------------------------------
                int stageId;
                int recordStatusId;

                // 🔴 CLOSE overrides everything
                if (dto.IsCloseFlag == true)
                {
                    stageId =  ledgerStageId;
                    recordStatusId = closeStatusId;
                }
                else if (dto.IsBillReviewReq == true)
                {
                    stageId = pendingReviewStageId;
                    recordStatusId = openStatusId;
                }
                else
                {
                    stageId = PendingStageId;
                    recordStatusId = openStatusId;
                }

                // ----------------------------------------------------
                // 🔹 3. Create Ledger (Parent)
                // ----------------------------------------------------
                var ledger = new MemberLedger
                {
                    MemberID = dto.MemberID,
                    IsBillReviewReq = dto.IsBillReviewReq ?? false,
                    RecordStatusID = recordStatusId,
                    StageID = stageId,

                    BillReviewReqDate = dto.IsBillReviewReq == true
                        ? (dto.BillReviewReqDate ?? nowUtc)
                        : null,

                    AddDate = nowUtc,
                    AddedBy = currentUserId,
                    IsActive = true,
                    IsDelete = false
                };

                _context.MemberLedger.Add(ledger);
                await _context.SaveChangesAsync(); // Generates MemLedID

                // ----------------------------------------------------
                // 🔹 4. Generate CaseID
                // ----------------------------------------------------
                ledger.CaseID = $"BR-{ledger.MemLedID:D5}";
                await _context.SaveChangesAsync();

                // ----------------------------------------------------
                // 🔹 5. Add Ledger Details
                // ----------------------------------------------------
                if (dto.Details != null && dto.Details.Any())
                {
                    var detailEntities = new List<MemberLedgerDetails>();

                    foreach (var detailDto in dto.Details)
                    {
                        if (string.IsNullOrWhiteSpace(detailDto.ProviderName))
                            throw new ArgumentException("ProviderName is required.");

                        detailEntities.Add(new MemberLedgerDetails
                        {
                            MemLedID = ledger.MemLedID,
                            MemberID = dto.MemberID,
                            MemInsID = detailDto.MemInsID,
                            VisitTypeID = detailDto.VisitTypeID ?? 0,
                            MemVaultID = detailDto.MemVaultID ?? 0,
                            CPTs = detailDto.CPTs,
                            ProviderTypeID = detailDto.ProviderTypeID ?? 0,

                            // Financial
                            BilledAmt = detailDto.BilledAmt,
                            AllowedAmt = detailDto.AllowedAmt,
                            Deductible = detailDto.Deductible,
                            Copay = detailDto.Copay,
                            CoIns = detailDto.CoIns,
                            PatResponsibility = detailDto.PatResponsibility,
                            InsPaidAmt = detailDto.InsPaidAmt,
                            PatOwe = detailDto.PatOwe,
                            InsAdjAmt = detailDto.InsAdjAmt,

                            // Claim Info
                            ClaimNo = detailDto.ClaimNo,
                            DOS = detailDto.DOS ?? nowUtc,
                            ProviderName = detailDto.ProviderName,
                            ProviderAddress = detailDto.ProviderAddress,
                            ProviderPhone = detailDto.ProviderPhone,

                            ReviewComments = detailDto.ReviewComments,
                            AdditionalNotes = detailDto.AdditionalNotes,

                            AddDate = nowUtc,
                            AddedBy = currentUserId,
                            IsActive = true,
                            IsDelete = false,
                            IsDuplicate = detailDto.IsDuplicate ?? false
                        });
                    }

                    await _context.MemberLedgerDetails.AddRangeAsync(detailEntities);
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();

                return ledger.MemLedID;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }



        //complex

        public async Task<List<GetLedgerDto>> GetComplexLedgersAsync(LedgerFilterDto filter)
        {
            // --------------------------------------------------
            // Resolve REQUIRED Codes ONLY
            // --------------------------------------------------
            var codes = await _context.Codes
                .Where(c =>
                    (c.CodeType == "Stage" && c.CodeValue == "Complex") ||
                    (c.CodeType == "RecordStatus" &&
                        (c.CodeValue == "New" ||
                         c.CodeValue == "Open" ||
                         c.CodeValue == "Close"))
                )
                .ToListAsync();

            // --------------------------------------------------
            // Stage ID
            // --------------------------------------------------
            var complexStageId = codes
                .First(c => c.CodeType == "Stage" && c.CodeValue == "Complex")
                .CodeID;

            // --------------------------------------------------
            // RecordStatus IDs
            // --------------------------------------------------
            var newStatusId = codes
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "New")
                .CodeID;

            var openStatusId = codes
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open")
                .CodeID;

            var closeStatusId = codes
                .First(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close")
                .CodeID;

            // IMPORTANT: make this nullable to match RecordStatusID (int?)
            int?[] validStatuses = { newStatusId, openStatusId, closeStatusId };

            // --------------------------------------------------
            // BASE QUERY – ONLY COMPLEX CASES
            // --------------------------------------------------
            var query = _context.MemberLedger
     .Where(l =>
         l.IsActive &&
         !l.IsDelete &&

         // Bill Review Conditions
         l.IsCaseComplex == true &&


         // ONLY Complex Stage
         l.StageID == complexStageId &&

         // ONLY New / Open / Close
         validStatuses.Contains(l.RecordStatusID)
     );

            // --------------------------------------------------
            // OPTIONAL FILTERS
            // --------------------------------------------------
            if (filter.MemberId > 0)
            {
                query = query.Where(l => l.MemberID == filter.MemberId);
            }

            // --------------------------------------------------
            // DATE FILTER (DETAILS.DOS)
            // --------------------------------------------------
            if (filter.FromDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS >= filter.FromDate.Value));
            }

            if (filter.ToDate.HasValue)
            {
                query = query.Where(l =>
                    l.Details.Any(d =>
                        d.IsActive &&
                        !d.IsDelete &&
                        d.DOS <= filter.ToDate.Value));
            }

            // --------------------------------------------------
            // PROJECTION
            // --------------------------------------------------
            var ledgers = await query
                .Select(l => new GetLedgerDto
                {
                    MemLedID = l.MemLedID,
                    MemberID = l.MemberID,

                    RecordStatusID = l.RecordStatusID,
                    RecordStatus = l.RecordStatus != null
                        ? l.RecordStatus.CodeValue
                        : string.Empty,

                    StageID = l.StageID ?? 0,
                    Stage = l.Stage != null
                        ? l.Stage.CodeValue
                        : string.Empty,

                    CaseID = l.CaseID ?? string.Empty,
                    IsBillReviewReq = l.IsBillReviewReq,
                    BillReviewReqDate = l.BillReviewReqDate,

                    Details = l.Details
                        .Where(d => d.IsActive && !d.IsDelete)
                        .Select(d => new GetLedgerDetailDto
                        {
                            MemLDID = d.MemLDID,
                            MemLedID = d.MemLedID,
                            MemVaultID = d.MemVaultID,
                            ClaimNo = d.ClaimNo ?? string.Empty,
                            DOS = d.DOS,
                            ProviderName = d.ProviderName ?? string.Empty,
                            ProviderAddress = d.ProviderAddress ?? string.Empty,
                            ProviderPhone = d.ProviderPhone ?? string.Empty,
                            CPTs = d.CPTs ?? string.Empty,
                            ProviderTypeID = d.ProviderTypeID,
                            BilledAmt = d.BilledAmt,
                            AllowedAmt = d.AllowedAmt,
                            Deductible = d.Deductible,
                            Copay = d.Copay,
                            CoIns = d.CoIns,
                            PatResponsibility = d.PatResponsibility,
                            InsPaidAmt = d.InsPaidAmt,
                            PatOwe = d.PatOwe,
                           // PatPaidAmt = d.PatPaidAmt,
                            ReviewComments = d.ReviewComments ?? string.Empty,
                            AdditionalNotes = d.AdditionalNotes ?? string.Empty
                        })
                        .ToList(),

                    CPTsList = string.Join(",",
                        l.Details
                            .Where(d => d.IsActive && !d.IsDelete && !string.IsNullOrEmpty(d.CPTs))
                            .Select(d => d.CPTs))
                })
                .ToListAsync();

            return ledgers;
        }

        public async Task<ClaimSummaryResponseDto?> GetComplexClaimSummary(int memLedId)
        {
            var header = await (
                from ml in _context.MemberLedger
                join m in _context.Member on ml.MemberID equals m.MemberID
                where ml.MemLedID == memLedId
                  && ml.IsCaseComplex == true
                select new ClaimHeaderDto
                {
                    FamilyID = m.FamilyID,
                    MemberName = m.FirstName + " " + m.LastName,
                    DOB = m.DOB
                }
            ).FirstOrDefaultAsync();

            if (header == null)
                return null;

            var details = await (
                from ml in _context.MemberLedger
                join mld in _context.MemberLedgerDetails
                    on ml.MemLedID equals mld.MemLedID
                join mi in _context.MemberInsurance
                    on mld.MemInsID equals mi.MemInsID
                join status in _context.Codes
                    on ml.BRCCStatusID equals status.CodeID into statusJoin
                from status in statusJoin.DefaultIfEmpty()
                join visit in _context.Codes
                    on mld.VisitTypeID equals visit.CodeID into visitJoin
                from visit in visitJoin.DefaultIfEmpty()
                where ml.MemLedID == memLedId
                select new ClaimDetailDto
                {
                    PolicyID = mi.PolicyID,
                    ClaimNo = mld.ClaimNo,
                    Status = status != null ? status.CodeValue : "Awaiting Schedule",


                    DOS = mld.DOS,
                    VisitType = visit.CodeValue,
                    ProviderName = mld.ProviderName,
                    CPTs = mld.CPTs
                }
            ).ToListAsync();

            return new ClaimSummaryResponseDto
            {
                Header = header,
                Details = details
            };
        }

        public async Task<string> ScheduleComplexCaseAsync(ScheduleComplexCaseDto dto)
        {
            var ledger = await _context.MemberLedger
                .FirstOrDefaultAsync(x => x.MemLedID == dto.MemLedId);

            if (ledger == null)
                return "Case not found";

            // 🔐 VALIDATION
            if (ledger.IsCaseComplex != true)
                return "Case is not marked as Complex";

            if (ledger.IsMemAcceptedBRComplex != true)
                return "Member has not accepted Complex Review";

            if (ledger.IsMemPaidForBRComplex != true)
                return "Member has not paid for Complex Review";

            if (ledger.MemPaidBRComplexAmt == null || ledger.MemPaidBRComplexAmt <= 0)
                return "Payment amount not found";

            // ✅ Save meeting details
            ledger.BRComplexReviewerID = dto.ReviewerId;
            ledger.BRComplexConCallDateTime = dto.MeetingDateTime;
            ledger.BRComplexConCallDetails = dto.MeetingLink;

            // 🔄 Update Status → Scheduled
            var scheduledStatus = await _context.Codes
                .FirstOrDefaultAsync(x =>
                    x.CodeType == "BRCCStatus" &&
                    x.CodeValue == "Scheduled");

            if (scheduledStatus != null)
                ledger.BRCCStatusID = scheduledStatus.CodeID;

            ledger.ModifiedDate = DateTime.Now;

            await _context.SaveChangesAsync();

            // 📧 Send Email
            await SendComplexCaseScheduledEmail(ledger, dto);

            return "Complex case scheduled successfully";
        }
        private async Task SendComplexCaseScheduledEmail(
            MemberLedger ledger,
            ScheduleComplexCaseDto dto)
        {
            var member = await _context.Member
                .FirstOrDefaultAsync(x => x.MemberID == ledger.MemberID);

            var reviewer = await _context.User
                .FirstOrDefaultAsync(x => x.UserID == dto.ReviewerId);

            if (member == null || reviewer == null)
                return;

            var subject = "Complex Case Scheduled";

            var body = $@"
    <h3>Dear {member.FirstName},</h3>
    <p>Your complex case has been scheduled.</p>
    <p><b>Date:</b> {dto.MeetingDateTime:dddd, MMM dd yyyy hh:mm tt}</p>
    <p><b>Reviewer:</b> {reviewer.FirstName} {reviewer.LastName}</p>
    <p><b>Meeting Link:</b> 
        <a href='{dto.MeetingLink}'>Join Meeting</a>
    </p>
    <br/>
    <p>Regards,<br/>Active Patients Team</p>";

            var mailMember = new Mailrequest
            {
                Email = member.EmailID,
                Subject = subject,
                Emailbody = body
            };

            var mailReviewer = new Mailrequest
            {
                Email = reviewer.EmailID,
                Subject = subject,
                Emailbody = body
            };

            await emailService.SendEmailAsync(mailMember);
            await emailService.SendEmailAsync(mailReviewer);
        }

    }
}


    




