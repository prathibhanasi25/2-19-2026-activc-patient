using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Services;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;
using System.Data;

public class ReportService : IReportService
{
    private readonly ApplicationDbContext _context;

    public ReportService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<NonActiveMemberSummaryDto>>
GetNonActiveMembersAsync_REPORT(NonActiveMemberFilterDto filter)
    {
        DateTime fromDate;
        DateTime toDate;

        if (filter.FromDate.HasValue && filter.ToDate.HasValue)
        {
            fromDate = filter.FromDate.Value.Date;
            toDate = filter.ToDate.Value.Date.AddDays(1).AddTicks(-1);
        }
        else
        {
            int days = filter.Days ?? 30;
            fromDate = DateTime.Now.AddDays(-days);
            toDate = DateTime.Now;
        }

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        var query =
            from m in _context.Member.AsNoTracking()
            join u in _context.User.AsNoTracking()
                on m.IsMemberLinkID equals u.UserID
            where m.IsActive && !m.IsDelete
                  && m.HasLogin
                  && u.IsActive && !u.IsDelete
                  && (
                        u.LastLoginDate == null
                     || u.LastLoginDate < fromDate
                     )
            select new NonActiveMemberSummaryDto
            {
                MemberID = m.MemberID,
                FamilyID = m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                LastLoginDate = u.LastLoginDate
            };

        int totalRecords = await query.CountAsync();

        var data = await query
            .OrderBy(x => x.LastLoginDate == null)
            .ThenByDescending(x => x.LastLoginDate)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<NonActiveMemberSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }
   
    
    
    public async Task<PagedResult<EligibilityReportSummaryDto>>
                GetEligibilityReportAsync(EligibilityReportFilterDto filter)
    {
        DateTime fromDate;
        DateTime toDate;

        if (filter.FromDate.HasValue && filter.ToDate.HasValue)
        {
            fromDate = filter.FromDate.Value.Date;
            toDate = filter.ToDate.Value.Date.AddDays(1).AddTicks(-1);
        }
        else
        {
            fromDate = DateTime.MinValue;
            toDate = DateTime.MaxValue;
        }

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        var query =
            from mi in _context.MemberInsurance.AsNoTracking()
            join m in _context.Member.AsNoTracking()
                on mi.MemberID equals m.MemberID
            join eli in _context.MemberInsEligibility.AsNoTracking()
                on mi.MemInsID equals eli.MemInsID
            join bt in _context.Codes.AsNoTracking()
                on mi.BenefitTypeID equals bt.CodeID
            join pt in _context.Codes.AsNoTracking()
           on mi.PolicyTypeID equals pt.CodeID
            where mi.IsActive && !mi.IsDelete
                  && eli.IsActive && !eli.IsDelete
                  && mi.AddDate >= fromDate
                  && mi.AddDate <= toDate
                  && (
                      string.IsNullOrEmpty(filter.EligibilityStatus)
                      || eli.EligibilityStatus == filter.EligibilityStatus
                  )
            select new EligibilityReportSummaryDto
            {
                MemberID = m.MemberID,
                FamilyID=m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                PolicyType = pt.CodeValue,
                BenefitType = bt.CodeValue,
                InsuranceAddDate = mi.AddDate,
                EligibilityStatus = eli.EligibilityStatus
            };

        int totalRecords = await query.CountAsync();

        var data = await query
            .OrderByDescending(x => x.InsuranceAddDate)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<EligibilityReportSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }


  
    public async Task<PagedResult<PendingLedgerReportSummaryDto>>
        GetPendingLedgerReportAsync(PendingLedgerReportFilterDto filter)
    {
        DateTime fromDate;
        DateTime toDate;

        if (filter.FromDate.HasValue && filter.ToDate.HasValue)
        {
            fromDate = filter.FromDate.Value.Date;
            toDate = filter.ToDate.Value.Date.AddDays(1);
        }
        else
        {
            fromDate = DateTime.MinValue;
            toDate = DateTime.MaxValue;
        }

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        // 🔹 Base filtered MemberVaults (NO LEDGER)
        var baseMv =
            from mv in _context.MemberVault.AsNoTracking()
            where mv.IsActive
                  && !mv.IsDelete
                  && mv.AddDate >= fromDate
                  && mv.AddDate < toDate
                  && !_context.MemberLedgerDetails.Any(ld =>
                         ld.MemVaultID == mv.MemVaultID &&
                         ld.IsActive &&
                         !ld.IsDelete)
            select mv;

        // 🔹 Latest AddDate per Member
        var latestPerMember =
            from mv in baseMv
            group mv by mv.MemberID into g
            select new
            {
                MemberID = g.Key,
                MaxAddDate = g.Max(x => x.AddDate)
            };

        // 🔹 Join back to get ONE MemVault per Member
        var query =
            from mv in baseMv
            join lm in latestPerMember
                on new { mv.MemberID, mv.AddDate }
                equals new { lm.MemberID, AddDate = lm.MaxAddDate }
            join m in _context.Member.AsNoTracking()
                on mv.MemberID equals m.MemberID
            select new PendingLedgerReportSummaryDto
            {
                MemVaultID = mv.MemVaultID,
                MemberID = m.MemberID,
                FamilyID = m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                AddDate = mv.AddDate
            };

        // 🔹 Count
        int totalRecords = await query.CountAsync();

        // 🔹 Page
        var data = await query
            .OrderByDescending(x => x.AddDate)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<PendingLedgerReportSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }



    public async Task<PagedResult<BillReportSummaryDto>>
GetNewBillsReportAsync(BillReportFilterDto filter)
    {
        // 🔹 RecordStatusID = New
        int newStatusId = await _context.Codes
            .Where(c => c.CodeType == "RecordStatus"
                        && c.CodeValue == "New"
                        && c.IsActive
                        && !c.IsDelete)
            .Select(c => c.CodeID)
            .FirstAsync();

        DateTime fromDate = filter.FromDate ?? DateTime.MinValue;
        DateTime toDate = filter.ToDate?.AddDays(1) ?? DateTime.MaxValue;

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        // 🔹 Base bills (New only)
        var baseBills =
            from b in _context.Bills.AsNoTracking()
            where b.IsActive
                  && !b.IsDelete
                  && b.RecordStatusID == newStatusId
                  && b.UploadedAt >= fromDate
                  && b.UploadedAt < toDate
            select b;

        // 🔹 Latest bill per Member
        var latestPerMember =
            from b in baseBills
            group b by b.MemberID into g
            select new
            {
                MemberID = g.Key,
                LatestUploadedAt = g.Max(x => x.UploadedAt)
            };

        // 🔹 Join back → ONE bill per member
        var query =
            from b in baseBills
            join lb in latestPerMember
                on new { b.MemberID, b.UploadedAt }
                equals new { lb.MemberID, UploadedAt = lb.LatestUploadedAt }
            join m in _context.Member.AsNoTracking()
                on b.MemberID equals m.MemberID
            select new BillReportSummaryDto
            {
                BillID = b.BillID,
                MemberID = b.MemberID,
                FamilyID = m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                UploadedAt = b.UploadedAt
            };

        // 🔹 Count (unique members)
        int totalRecords = await query.CountAsync();

        // 🔹 Paging
        var data = await query
            .OrderByDescending(x => x.UploadedAt)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<BillReportSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }

    public async Task<PagedResult<PendingBillReviewReportSummaryDto>>
GetPendingBillReviewReportAsync(PendingBillReviewReportFilterDto filter)
    {
        DateTime fromDate = filter.FromDate?.Date ?? DateTime.MinValue;
        DateTime toDate = filter.ToDate?.Date.AddDays(1) ?? DateTime.MaxValue;

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        int pendingReviewStageId = 67;
        int scoreCardStageId = 68;
        int complexStageId = 69;

        int newStatusId = 57;   // RecordStatus = New

        var query =
            from l in _context.MemberLedger.AsNoTracking()
            join m in _context.Member.AsNoTracking()
                on l.MemberID equals m.MemberID
            join st in _context.Codes.AsNoTracking()
                on l.StageID equals st.CodeID
            join rs in _context.Codes.AsNoTracking()
                on l.RecordStatusID equals rs.CodeID
            where l.IsActive
                  && !l.IsDelete
                  && l.AddDate >= fromDate
                  && l.AddDate < toDate
                  && st.CodeType == "Stage"
                  && rs.CodeType == "RecordStatus"

                  // ✅ CORE BUSINESS RULE
                  && (
                        // ScoreCard → ALL
                        l.StageID == scoreCardStageId

                     // Complex → ALL
                     || l.StageID == complexStageId

                     // Pending Review → ONLY New
                     || (l.StageID == pendingReviewStageId
                         && l.RecordStatusID == newStatusId)
                  )

                  // 🔹 Optional UI stage filter
                  && (
                        !filter.StageID.HasValue
                     || l.StageID == filter.StageID.Value
                  )

            select new PendingBillReviewReportSummaryDto
            {
                MemLedID = l.MemLedID,
                CaseID = l.CaseID,
                MemberID = m.MemberID,
                FamilyID = m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                StageID = l.StageID,
                Stage = st.CodeValue,
                RecordStatusID = l.RecordStatusID,
                RecordStatus = rs.CodeValue,
                AddDate = l.AddDate
            };

        int totalRecords = await query.CountAsync();

        var data = await query
            .OrderByDescending(x => x.AddDate)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<PendingBillReviewReportSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }


    public async Task<byte[]> ExportNonActiveMembersToExcelAsync(
    NonActiveMemberFilterDto filter)
{
    var query = _context.Member
        .Where(m => m.IsActive && !m.IsDelete)
        .Select(m => new NonActiveMemberSummaryDto
        {
            MemberID = m.MemberID,
            FamilyID = m.FamilyID,
            MemberName = m.FirstName + " " + m.LastName,
            LastLoginDate = m.ModifiedDate ?? m.AddDate
        });

    if (filter.FromDate.HasValue)
        query = query.Where(x => x.LastLoginDate >= filter.FromDate.Value);

    if (filter.ToDate.HasValue)
        query = query.Where(x => x.LastLoginDate <= filter.ToDate.Value);

    var data = await query
        .OrderBy(x => x.LastLoginDate)
        .ToListAsync();

    using var package = new ExcelPackage();
    var sheet = package.Workbook.Worksheets.Add("Non-Active Members");

    sheet.Cells[1, 1].Value = "Family ID";
    sheet.Cells[1, 2].Value = "Member ID";
    sheet.Cells[1, 3].Value = "Member Name";
    sheet.Cells[1, 4].Value = "Last Active";

    sheet.Cells[1, 1, 1, 4].Style.Font.Bold = true;

    int row = 2;
    foreach (var item in data)
    {
        sheet.Cells[row, 1].Value = item.FamilyID;
        sheet.Cells[row, 2].Value = item.MemberID;
        sheet.Cells[row, 3].Value = item.MemberName;
        sheet.Cells[row, 4].Value = item.LastLoginDate.ToString("dd-MMM-yyyy");
        row++;
    }

    sheet.Cells.AutoFitColumns();

    return package.GetAsByteArray();
}


    public async Task<PagedResult<ComplexReviewReportSummaryDto>>
    GetComplexReviewReportAsync(ComplexReportFilterDto filter)
    {
        DateTime fromDate = filter.FromDate?.Date ?? DateTime.MinValue;
        DateTime toDate = filter.ToDate?.Date.AddDays(1) ?? DateTime.MaxValue;

        int skip = (filter.PageNumber - 1) * filter.PageSize;

        // 🔹 Get Close RecordStatus ID dynamically
        int closeStatusId = await _context.Codes
            .Where(c => c.CodeType == "RecordStatus"
                        && c.CodeValue == "Close"
                        && c.IsActive
                        && !c.IsDelete)
            .Select(c => c.CodeID)
            .SingleAsync();

        var query =
            from l in _context.MemberLedger.AsNoTracking()

            join m in _context.Member.AsNoTracking()
                on l.MemberID equals m.MemberID

            join st in _context.Codes.AsNoTracking()
                on l.StageID equals st.CodeID

            join rs in _context.Codes.AsNoTracking()
                on l.RecordStatusID equals rs.CodeID

            where l.IsActive
                  && !l.IsDelete
                  && l.AddDate >= fromDate
                  && l.AddDate < toDate

                // ✅ ONLY COMPLEX CASES
                && l.IsCaseComplex == true


                  // ✅ EXCLUDE CLOSED
                  && l.RecordStatusID != closeStatusId

                  && st.CodeType == "Stage"
                  && rs.CodeType == "RecordStatus"

            select new ComplexReviewReportSummaryDto
            {
                MemLedID = l.MemLedID,
                CaseID = l.CaseID,
                MemberID = m.MemberID,
                FamilyID = m.FamilyID,
                MemberName = (m.FirstName + " " + m.LastName).Trim(),
                StageID = l.StageID,
                Stage = st.CodeValue,
                RecordStatusID = l.RecordStatusID,
                RecordStatus = rs.CodeValue,
                AddDate = l.AddDate
            };

        int totalRecords = await query.CountAsync();

        var data = await query
            .OrderByDescending(x => x.AddDate)
            .Skip(skip)
            .Take(filter.PageSize)
            .ToListAsync();

        return new PagedResult<ComplexReviewReportSummaryDto>
        {
            TotalRecords = totalRecords,
            PageNumber = filter.PageNumber,
            PageSize = filter.PageSize,
            Data = data
        };
    }




}


