using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using InsuranceClaimsAPI.Services;
using Microsoft.EntityFrameworkCore;
using System;
using System.Numerics;
using System.Security.Claims;
using System.Text.Json;
using static LedgerScorecardService;

public class LedgerScorecardService : ILedgerScorecardService
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IConfiguration _configuration;

    public LedgerScorecardService(ApplicationDbContext context, ICurrentUserService currentUser, IConfiguration configuration)
    {
        _context = context;
        _currentUser = currentUser;
       
    }

    public async Task<PatientReviewHeaderDto?> GetPatientReviewHeaderAsync(int memLedId)
    {
        return await (
            from ml in _context.MemberLedger
            join m in _context.Member
                on ml.MemberID equals m.MemberID

            // LEFT JOIN Reviewer
            join u in _context.User
                on ml.ReviewedBy equals u.UserID into userJoin
            from u in userJoin.DefaultIfEmpty()

            where ml.MemLedID == memLedId
                  && !ml.IsDelete
                  && !m.IsDelete

            select new PatientReviewHeaderDto
            {
                FamilyId = m.FamilyID,
                MemLedID = ml.MemLedID,
                MemberID = m.MemberID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),

                // ✅ EXACT DOS from Ledger Details
                DosReviewed = _context.MemberLedgerDetails
                    .Where(d => d.MemLedID == ml.MemLedID && !d.IsDelete)
                    .Select(d => d.DOS)
                    .FirstOrDefault(),

                ReviewedBy = ml.ReviewedBy,
                ReviewedByUserName = u != null
                    ? (u.FirstName + " " + u.LastName)
                    : string.Empty,

                BillReviewClosedDate = ml.BillReviewClosedDate,
                BRScoreCardStatusID = ml.BRScoreCardStatusID
            }
        )
        .AsNoTracking()
        .FirstOrDefaultAsync();
    }


    public async Task<List<LedgerDocumentCountDto>> GetLedgerDocumentCountsAsync(int memLedId)
    {
        // get all MemVaultIDs used in this ledger
        var vaultIds = await _context.MemberLedgerDetails
            .Where(x => x.MemLedID == memLedId && !x.IsDelete)
            .Select(x => x.MemVaultID)
            .Distinct()
            .ToListAsync();

        // LEFT JOIN codes → vault → count
        var result =
            from c in _context.Codes
            where c.CodeType == "DocumentType" && !c.IsDelete && c.IsActive
            join v in _context.MemberVault
                .Where(mv => vaultIds.Contains(mv.MemVaultID) && !mv.IsDelete)
                on c.CodeID equals v.DocumentTypeID into vaultDocs
            select new LedgerDocumentCountDto
            {
                DocumentTypeID = c.CodeID,
                DocumentTypeName = c.CodeValue,
                DocumentCount = vaultDocs.Count()
            };

        return await result.ToListAsync();
    }

    


    // ========================= SAVE =========================



    public async Task<SaveMemberScoreCardResponseDto>
    SaveMemberScoreCardAsync(SaveMemberScoreCardRequestDto request)
    {
        int? currentUserId = _currentUser.UserId;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        try
        {
            // ==========================================
            // 0️⃣ VALIDATE SCORECARD STATUS
            // ==========================================
            if (!request.BRScoreCardStatusID.HasValue)
            {
                return new SaveMemberScoreCardResponseDto
                {
                    Status = "Failed",
                    Message = "ScoreCard status is required."
                };
            }

            int PendingReviewStageId = await _context.Codes
                .Where(c => c.CodeType == "Stage" && c.CodeValue == "Pending Review")
                .Select(c => c.CodeID)
                .FirstAsync();

            int scoreCardStageId = await _context.Codes
                   .Where(c => c.CodeType == "Stage" && c.CodeValue == "ScoreCard")
                   .Select(c => c.CodeID)
                   .FirstAsync();

            int CompleteStageId = await _context.Codes
                   .Where(c => c.CodeType == "Stage" && c.CodeValue == "Complete")
                   .Select(c => c.CodeID)
                   .FirstAsync();
            int completedScoreCardStatusId = await _context.Codes
                .Where(c => c.CodeType == "BRScoreCardStatus" && c.CodeValue == "Completed")
                .Select(c => c.CodeID)
                .FirstAsync();

            int complexRecommendationId = await _context.Codes
                .Where(c => c.CodeType == "RecommendationCodeID" && c.CodeValue == "Complex Case")
                .Select(c => c.CodeID)
                .FirstAsync();

            int complexStageId = await _context.Codes
                .Where(c => c.CodeType == "Stage" && c.CodeValue == "Complex")
                .Select(c => c.CodeID)
                .FirstAsync();

            int NewStatusId = await _context.Codes
                .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "New")
                .Select(c => c.CodeID)
                .FirstAsync();

            int openStatusId = await _context.Codes
               .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open")
               .Select(c => c.CodeID)
               .FirstAsync();

            int closeStatusId = await _context.Codes
                .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close")
                .Select(c => c.CodeID)
                .FirstAsync();

            // ==========================================
            // 1️⃣ FINAL RECOMMENDATION VALIDATION
            // ==========================================
            if (request.BRScoreCardStatusID == completedScoreCardStatusId &&
                !request.FinalRecommendationCodeID.HasValue)
            {
                return new SaveMemberScoreCardResponseDto
                {
                    Status = "Failed",
                    Message = "Final recommendation is required when completing the ScoreCard."
                };
            }

            // ❗ DO NOT CLEAR VALUES FOR PENDING (DRAFT SAVE)

            // ==========================================
            // 2️⃣ VALIDATE LEDGER
            // ==========================================
            var ledger = await _context.MemberLedger
                .FirstOrDefaultAsync(l =>
                    l.MemLedID == request.MemLedID &&
                    l.MemberID == request.MemberID &&
                    l.IsActive &&
                    !l.IsDelete &&
                    l.IsBillReviewReq == true &&
                    l.IsMemAcceptedBR == true &&
                    l.IsMemPaidForBR == true &&
                    l.StageID == PendingReviewStageId
                );

            if (ledger == null)
            {
                return new SaveMemberScoreCardResponseDto
                {
                    Status = "Failed",
                    Message = "ScoreCard cannot be generated. Ledger does not satisfy required conditions."
                };
            }

            // ==========================================
            // 3️⃣ CREATE MEMBER SCORECARD
            // ==========================================
            var scoreCard = new MemberScoreCard
            {
                MemLedID = request.MemLedID,
                MemberID = request.MemberID,
                ReviewedBy = currentUserId,

                // 🔥 FIX #1 — STATUS SAVED
                BRScoreCardStatusID = request.BRScoreCardStatusID,

                FinalRecommendationCodeID = request.FinalRecommendationCodeID,
                PayPartialAmount = request.PayPartialAmount,
                ComplexReason = request.ComplexReason,

                SecB = "[]",
                SecC = "[]",
                SecD = "[]",

                AddDate = DateTime.UtcNow,
                AddedBy = currentUserId
            };

            _context.MemberScoreCard.Add(scoreCard);
            await _context.SaveChangesAsync();

            int memSCID = scoreCard.MemSCID;

            // ==========================================
            // 4️⃣ INSERT CHECKLIST ROWS
            // ==========================================
            var checklistRows = request.Checklists.Select(item =>
                new MemberScoreCardChecklist
                {
                    MemSCID = memSCID,
                    ChecklistMasterID = item.ChecklistMasterID,
                    Status = item.Status,
                    IsQuestionable = item.IsQuestionable,
                    Questions = item.Questions,
                    Comments = item.Comments,
                    AddDate = DateTime.UtcNow,
                    AddedBy = currentUserId,
                    IsActive = true,
                    IsDelete = false,
                    IsCommentRequired = _context.ChecklistMaster
                        .Where(c => c.ChecklistMasterID == item.ChecklistMasterID)
                        .Select(c => c.IsCommentRequired)
                        .FirstOrDefault()
                }).ToList();

            _context.MemberScoreCardChecklist.AddRange(checklistRows);
            await _context.SaveChangesAsync();

            // ==========================================
            // 5️⃣ BUILD JSON SNAPSHOTS
            // ==========================================
            string BuildSectionJson(string sectionCode)
            {
                var data =
                    from sc in _context.MemberScoreCardChecklist
                    join cm in _context.ChecklistMaster
                        on sc.ChecklistMasterID equals cm.ChecklistMasterID
                    where sc.MemSCID == memSCID
                          && cm.SectionCode == sectionCode
                    select new
                    {
                        cm.ChecklistMasterID,
                        cm.ChecklistText,
                        sc.Status,
                        sc.IsQuestionable,
                        sc.Questions,
                        sc.Comments
                    };

                return System.Text.Json.JsonSerializer.Serialize(data.ToList());
            }

            scoreCard.SecB = BuildSectionJson("SecB");
            scoreCard.SecC = BuildSectionJson("SecC");
            scoreCard.SecD = BuildSectionJson("SecD");

            scoreCard.ModifiedDate = DateTime.UtcNow;
            scoreCard.ModifiedBy = currentUserId;

            _context.MemberScoreCard.Update(scoreCard);
            await _context.SaveChangesAsync();

           

            bool isCompleted = request.BRScoreCardStatusID == completedScoreCardStatusId;

            if (isCompleted)
            {
                bool isComplex =
                    request.FinalRecommendationCodeID == complexRecommendationId;

                ledger.ReviewedBy = currentUserId;
                ledger.BRScoreCardStatusID = completedScoreCardStatusId;
                ledger.BillReviewClosedDate = DateTime.UtcNow;

                if (isComplex)
                {
                    ledger.IsCaseComplex = true;
                    ledger.StageID = scoreCardStageId;
                    ledger.RecordStatusID = closeStatusId;
                }
                else
                {
                    ledger.IsCaseComplex = false;
                    ledger.StageID = CompleteStageId;
                    ledger.RecordStatusID = closeStatusId;
                }
            }
            else
            {
                // Draft / Release logic
                ledger.StageID = scoreCardStageId;
                ledger.RecordStatusID = openStatusId;

                if (ledger.BRScoreCardReleaseDate == null)
                    ledger.BRScoreCardReleaseDate = DateTime.UtcNow;
            }

            ledger.ModifiedBy = currentUserId;
            ledger.ModifiedDate = DateTime.UtcNow;

            _context.MemberLedger.Update(ledger);
            await _context.SaveChangesAsync();





            await transaction.CommitAsync();

            return new SaveMemberScoreCardResponseDto
            {
                MemSCID = memSCID,
                Status = "Success",
                Message = "ScoreCard saved successfully."
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }


    public async Task<SaveMemberScoreCardResponseDto> UpdateMemberScoreCardAsync(
        int memSCID,
        SaveMemberScoreCardRequestDto request)
    {
        int? currentUserId = _currentUser.UserId;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        try
        {
            // ==========================================
            // 0️⃣ VALIDATE SCORECARD STATUS
            // ==========================================
            if (!request.BRScoreCardStatusID.HasValue)
            {
                return new SaveMemberScoreCardResponseDto
                {
                    Status = "Failed",
                    Message = "ScoreCard status is required."
                };
            }

            // ==========================================
            // 1️⃣ RESOLVE REQUIRED CODES (MATCH DB EXACTLY)
            // ==========================================
            int completedScoreCardStatusId = await _context.Codes
                .Where(c => c.CodeType == "BRScoreCardStatus"
                         && c.CodeValue == "Completed"
                         && c.IsActive && !c.IsDelete)
                .Select(c => c.CodeID)
                .FirstAsync();

            int PendingScoreCardStatusId = await _context.Codes
               .Where(c => c.CodeType == "BRScoreCardStatus"
                        && c.CodeValue == "Pending"
                        && c.IsActive && !c.IsDelete)
               .Select(c => c.CodeID)
               .FirstAsync();

            int complexRecommendationId = await _context.Codes
                .Where(c => c.CodeType == "RecommendationCodeID"
                         && c.CodeValue == "Complex Case"
                         && c.IsActive && !c.IsDelete)
                .Select(c => c.CodeID)
                .FirstAsync();

            int complexStageId = await _context.Codes
                .Where(c => c.CodeType == "Stage"
                         && c.CodeValue == "Complex"
                         && c.IsActive && !c.IsDelete)
                .Select(c => c.CodeID)
                .FirstAsync();

            int openStatusId = await _context.Codes
                .Where(c => c.CodeType == "RecordStatus"
                         && c.CodeValue == "Open"
                         && c.IsActive && !c.IsDelete)
                .Select(c => c.CodeID)
                .FirstAsync();

            int closeStatusId = await _context.Codes
                .Where(c => c.CodeType == "RecordStatus"
                         && c.CodeValue == "Close"
                         && c.IsActive && !c.IsDelete)
                .Select(c => c.CodeID)
                .FirstAsync();

            // ==========================================
            // 2️⃣ FINAL RECOMMENDATION VALIDATION
            // ==========================================
            if (request.BRScoreCardStatusID == completedScoreCardStatusId &&
                !request.FinalRecommendationCodeID.HasValue)
            {
                return new SaveMemberScoreCardResponseDto
                {
                    Status = "Failed",
                    Message = "Final recommendation is required when completing the ScoreCard."
                };
            }

            // 🚨 IMPORTANT FIX
            // ❌ DO NOT CLEAR VALUES FOR PENDING
            // Pending = draft save

            // ==========================================
            // 3️⃣ LOAD EXISTING SCORECARD
            // ==========================================
            var scoreCard = await _context.MemberScoreCard
                .FirstOrDefaultAsync(x => x.MemSCID == memSCID);

            if (scoreCard == null)
                throw new ApplicationException("ScoreCard not found");

            // ==========================================
            // 4️⃣ UPDATE SCORECARD (PARENT)
            // ==========================================
            scoreCard.FinalRecommendationCodeID = request.FinalRecommendationCodeID;
            scoreCard.PayPartialAmount = request.PayPartialAmount;
            scoreCard.ComplexReason = request.ComplexReason;
            scoreCard.ModifiedDate = DateTime.UtcNow;
            scoreCard.ModifiedBy = currentUserId;

            _context.MemberScoreCard.Update(scoreCard);
            await _context.SaveChangesAsync();

            // ==========================================
            // 5️⃣ UPDATE CHECKLIST ROWS
            // ==========================================
            var existingChecklists = await _context.MemberScoreCardChecklist
                .Where(x => x.MemSCID == memSCID && x.IsActive && !x.IsDelete)
                .ToListAsync();

            foreach (var item in request.Checklists)
            {
                var row = existingChecklists
                    .FirstOrDefault(x => x.ChecklistMasterID == item.ChecklistMasterID);

                if (row == null) continue;

                row.Status = item.Status;
                row.IsQuestionable = item.IsQuestionable;
                row.Questions = item.Questions;
                row.Comments = item.Comments;
                row.ModifiedDate = DateTime.UtcNow;
                row.ModifiedBy = currentUserId;
            }

            await _context.SaveChangesAsync();

            // ==========================================
            // 6️⃣ REBUILD JSON SNAPSHOTS (SecB, SecC, SecD)
            // ==========================================
            string BuildSectionJson(string sectionCode)
            {
                var data =
                    from sc in _context.MemberScoreCardChecklist
                    join cm in _context.ChecklistMaster
                        on sc.ChecklistMasterID equals cm.ChecklistMasterID
                    where sc.MemSCID == memSCID
                          && cm.SectionCode == sectionCode
                          && sc.IsActive
                          && !sc.IsDelete
                    orderby cm.DisplayOrder
                    select new
                    {
                        cm.ChecklistMasterID,
                        cm.ChecklistText,
                        sc.Status,
                        sc.IsQuestionable,
                        sc.Questions,
                        sc.Comments
                    };

                return System.Text.Json.JsonSerializer.Serialize(data.ToList());
            }

            scoreCard.SecB = BuildSectionJson("SecB");
            scoreCard.SecC = BuildSectionJson("SecC");
            scoreCard.SecD = BuildSectionJson("SecD");
            scoreCard.ModifiedDate = DateTime.UtcNow;
            scoreCard.ModifiedBy = currentUserId;

            _context.MemberScoreCard.Update(scoreCard);
            await _context.SaveChangesAsync();

            // ==========================================
            // 7️⃣ UPDATE LEDGER ONLY WHEN COMPLETED
            // ==========================================
            if (request.BRScoreCardStatusID == completedScoreCardStatusId)
            {
                var ledger = await _context.MemberLedger
                    .FirstOrDefaultAsync(l =>
                        l.MemLedID == scoreCard.MemLedID &&

                        l.IsActive &&
                        !l.IsDelete);

                if (ledger == null)
                    throw new ApplicationException("Ledger not found");

                bool isComplex =
                    request.FinalRecommendationCodeID == complexRecommendationId;

                ledger.ReviewedBy = currentUserId;
                ledger.BRScoreCardStatusID = completedScoreCardStatusId;
                ledger.BillReviewClosedDate = DateTime.UtcNow;

                if (isComplex)
                {
                    ledger.IsCaseComplex = true;
                    ledger.StageID = complexStageId;
                    ledger.RecordStatusID = openStatusId;
                    ledger.BRScoreCardStatusID = PendingScoreCardStatusId;
                }
                else
                {
                    ledger.IsCaseComplex = false;
                    ledger.RecordStatusID = closeStatusId;
                }

                ledger.ModifiedBy = currentUserId;
                ledger.ModifiedDate = DateTime.UtcNow;
                ledger.BRScoreCardReleaseDate= DateTime.UtcNow;
                _context.MemberLedger.Update(ledger);
                await _context.SaveChangesAsync();
            }

            // ==========================================
            // 8️⃣ COMMIT
            // ==========================================
            await transaction.CommitAsync();

            return new SaveMemberScoreCardResponseDto
            {
                MemSCID = memSCID,
                Status = "Updated",
                Message = "ScoreCard updated successfully."
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }





    public async Task<GetMemberScoreCardResponseDto?>
  GetScoreCardByMemLedIDAsync(int memLedID)
    {
        try
        {
            // First, get the scorecard with includes for navigation properties
            var scoreCardEntity = await _context.MemberScoreCard
                .Include(x => x.Checklists)
                    .ThenInclude(c => c.ChecklistMaster)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.MemLedID == memLedID);

            if (scoreCardEntity == null)
                return null;

            // Get reviewer name separately with LEFT JOIN
            var reviewerName = string.Empty;
            if (scoreCardEntity.ReviewedBy.HasValue)
            {
                var reviewer = await _context.User
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.UserID == scoreCardEntity.ReviewedBy.Value);
                
                if (reviewer != null)
                {
                    reviewerName = $"{reviewer.FirstName} {reviewer.LastName}".Trim();
                }
            }

            // Build the response DTO
            var result = new GetMemberScoreCardResponseDto
            {
                MemSCID = scoreCardEntity.MemSCID,
                MemLedID = scoreCardEntity.MemLedID,
                MemberID = scoreCardEntity.MemberID,
                ReviewedBy = scoreCardEntity.ReviewedBy,
                ReviewedByUserName = reviewerName,
                FinalRecommendationCodeID = scoreCardEntity.FinalRecommendationCodeID,
                PayPartialAmount = scoreCardEntity.PayPartialAmount,
                ComplexReason = scoreCardEntity.ComplexReason,
                Checklists = scoreCardEntity.Checklists
                    .Where(sc => sc.IsActive && !sc.IsDelete)
                    .OrderBy(sc => sc.ChecklistMaster != null ? sc.ChecklistMaster.SectionCode : "")
                    .ThenBy(sc => sc.ChecklistMaster != null ? sc.ChecklistMaster.DisplayOrder : 0)
                    .Select(sc => new GetScoreCardChecklistDto
                    {
                        ChecklistMasterID = sc.ChecklistMasterID,
                        ChecklistText = sc.ChecklistMaster != null ? sc.ChecklistMaster.ChecklistText : "",
                        SectionCode = sc.ChecklistMaster != null ? sc.ChecklistMaster.SectionCode : "",
                        Status = sc.Status,
                        IsQuestionable = sc.IsQuestionable,
                        Questions = sc.Questions,
                        Comments = sc.Comments
                    })
                    .ToList()
            };

            return result;
        }
        catch (Exception ex)
        {
            // Log exception (consider using ILogger)
            throw new ApplicationException($"Error retrieving scorecard for ledger {memLedID}: {ex.Message}", ex);
        }
    }








    public async Task<List<ChecklistItemDto>> GetSecBChecklistAsync()
    {
        return await _context.ChecklistMaster
            .Where(c =>
                c.SectionCode == "SecB" &&
                c.IsActive &&
                !c.IsDelete
            )
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new ChecklistItemDto
            {
                ChecklistMasterID = c.ChecklistMasterID,
                ChecklistText = c.ChecklistText
            })
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<ChecklistItemDto>> GetSecCChecklistAsync()
    {
        return await _context.ChecklistMaster
            .Where(c =>
                c.SectionCode == "SecC" &&
                c.IsActive &&
                !c.IsDelete
            )
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new ChecklistItemDto
            {
                ChecklistMasterID = c.ChecklistMasterID,
                ChecklistText = c.ChecklistText
            })
            .AsNoTracking()
            .ToListAsync();
    }
    public async Task<List<ChecklistItemDto>> GetSecDChecklistAsync()
    {
        return await _context.ChecklistMaster
            .Where(c =>
                c.SectionCode == "SecD" &&
                c.IsActive &&
                !c.IsDelete
            )
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new ChecklistItemDto
            {
                ChecklistMasterID = c.ChecklistMasterID,
                ChecklistText = c.ChecklistText
            })
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<FamilyInsuranceDTO>>
  GetMemberInsuranceByLedger_EligibilityScoreCard(int memLedId)
    {
        if (memLedId <= 0)
            return new List<FamilyInsuranceDTO>();

        // ------------------------------------------------------
        // FETCH INSURANCE USED IN THIS LEDGER
        // ------------------------------------------------------
        var memberInsuranceList = await _context.MemberInsurance
            .Where(i =>
                i.IsActive &&

                // 🔑 Insurance MUST be used in this ledger
                _context.MemberLedgerDetails.Any(ld =>
                    ld.MemInsID == i.MemInsID &&
                    ld.MemLedID == memLedId &&
                    ld.IsActive &&
                    !ld.IsDelete &&

                    // 🔒 Ledger must be valid
                    _context.MemberLedger.Any(ml =>
                        ml.MemLedID == memLedId &&
                        ml.IsActive &&
                        !ml.IsDelete
                    )
                )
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
                SubscriberName = u.Subscriber.FirstName,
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

        // ------------------------------------------------------
        // MAP TO DTO (NO EXISTING LOGIC REMOVED)
        // ------------------------------------------------------
        var result = new List<FamilyInsuranceDTO>();

        foreach (var u in memberInsuranceList)
        {
            var dependentIds = string.IsNullOrWhiteSpace(u.DependentsID)
                ? Array.Empty<string>()
                : u.DependentsID
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(id => id.Trim())
                    .ToArray();

            string[] dependentNames = Array.Empty<string>();

            if (dependentIds.Length > 0)
            {
                int[] ids = dependentIds
                    .Where(id => int.TryParse(id, out _))
                    .Select(int.Parse)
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

    public async Task<List<LedgerDocumentDto_scorecardpopup>> GetLedgerDocumentsAsync_scorecard(
    int memLedId,
    int documentTypeId,
    HttpRequest request)
    {
        string baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

        var query =
            from ld in _context.MemberLedgerDetails
            join v in _context.MemberVault
                on ld.MemVaultID equals v.MemVaultID
            join c in _context.Codes
                on v.DocumentTypeID equals c.CodeID

            where ld.MemLedID == memLedId
                  && !ld.IsDelete
                  && !v.IsDelete
                  && v.IsActive
                  && v.DocumentTypeID == documentTypeId
                  && c.CodeType == "DocumentType"

            select new LedgerDocumentDto_scorecardpopup
            {
                MemVaultID = v.MemVaultID,
                DocumentTypeID = v.DocumentTypeID,
                DocumentTypeName = c.CodeValue,

                FileName = v.DocumentURL, // filename stored
                FileUrl = string.IsNullOrWhiteSpace(v.DocumentURL)
                    ? string.Empty
                    : $"{baseUrl}/api/MemberVault/Envelope/{Uri.EscapeDataString(v.DocumentURL)}",

                DateOfService = v.DateOfService,
                AddDate = v.AddDate
            };

        return await query
            .OrderByDescending(x => x.AddDate)
            .ToListAsync();
    }

    //ledgerentrylines for scorecard
    public async Task<List<GetMemberLedgerDetailDto_sub>> GetDetailsByMemLedIdAsync_Scorecard(int memLedId)
    {
        if (memLedId <= 0)
            return new List<GetMemberLedgerDetailDto_sub>();

        var details = await _context.MemberLedgerDetails
            .AsNoTracking()
            .Include(d => d.MemberInsurance) // required for PolicyID
            .Where(d =>
                d.MemLedID == memLedId
                && !d.IsDelete
                && !d.IsDuplicate      // ✅ EXCLUDE duplicate records
            )
            .OrderBy(d => d.MemLDID)
            .Select(d => new GetMemberLedgerDetailDto_sub
            {
                MemLDID = d.MemLDID,
                MemLedID = d.MemLedID,
                MemberID = d.MemberID,
                MemInsID = d.MemInsID,
                MemVaultID = d.MemVaultID,

                policyID = d.MemberInsurance != null
                    ? d.MemberInsurance.PolicyID
                    : null,

                VisitTypeID = d.VisitTypeID,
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
                IsDuplicate = d.IsDuplicate,

                AddDate = d.AddDate,
                ModifiedDate = d.ModifiedDate,
                AddedBy = d.AddedBy,
                ModifiedBy = d.ModifiedBy
            })
            .ToListAsync();

        return details;
    }



}






