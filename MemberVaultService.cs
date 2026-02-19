using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using InsuranceClaimsAPI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Claims;


namespace InsuranceClaimsAPI.Services
{
    public class MemberVaultService : IMemberVaultService
    {
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly ICurrentUserService _currentUser;
        public MemberVaultService(ApplicationDbContext context, IConfiguration configuration, ICurrentUserService currentUser)
        {
            _context = context;
            _configuration = configuration;
            _currentUser = currentUser;
        }
        public async Task<MergeResult> MergeBillsAsync(
     int memberId,
     int documentTypeId,
     List<int> billIds,
     string billStoragePath,
     string memberVaultStoragePath,
     HttpRequest request)
        {

            int? currentUserId = _currentUser.UserId;
            try
            {
                if (memberId <= 0)
                    return new MergeResult { Success = false, Message = "Invalid Member ID" };

                if (billIds == null || billIds.Count == 0)
                    return new MergeResult { Success = false, Message = "No bill IDs provided for merge." };

                // Validate optional billStoragePath
                if (!string.IsNullOrWhiteSpace(billStoragePath) && !Directory.Exists(billStoragePath))
                    return new MergeResult { Success = false, Message = $"Bill storage path does not exist: {billStoragePath}" };

                // Resolve MemberVault folder
                string resolvedVaultPath = memberVaultStoragePath;
                if (string.IsNullOrWhiteSpace(resolvedVaultPath))
                {
                    var profilePath = _configuration.GetSection("FileStorage")?.GetValue<string>("ProfilePhotoPath");
                    if (!string.IsNullOrWhiteSpace(profilePath))
                        resolvedVaultPath = Path.Combine(profilePath, "MemberVault");
                    else
                        resolvedVaultPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "MemberVault");
                }
                if (!Directory.Exists(resolvedVaultPath))
                    Directory.CreateDirectory(resolvedVaultPath);

                // Ensure member exists
                var member = await _context.Member.FirstOrDefaultAsync(m => m.MemberID == memberId && m.IsActive);
                if (member == null)
                    return new MergeResult { Success = false, Message = "Member not found" };

                // Fetch only the selected bills (and ensure they belong to member)
                var bills = await _context.Bills
                    .Where(b => billIds.Contains(b.BillID) && b.MemberID == memberId && b.IsActive && !b.IsDelete)
                    .OrderBy(b => b.UploadedAt)
                    .ToListAsync();

                if (bills == null || bills.Count == 0)
                    return new MergeResult { Success = false, Message = "No matching bills found for the provided bill IDs." };

                // Ensure user didn't pass IDs that don't match retrieved bills
                var missing = billIds.Except(bills.Select(b => b.BillID)).ToList();
                if (missing.Any())
                    return new MergeResult { Success = false, Message = $"Some bill IDs not found or not accessible: {string.Join(',', missing)}" };

                // --- NEW: enforce that DocumentTypeID is NOT NULL on all selected bills ---
                var billsWithNullDocType = bills.Where(b => b.DocumentTypeID == null).Select(b => b.BillID).ToList();
                if (billsWithNullDocType.Any())
                    return new MergeResult
                    {
                        Success = false,
                        Message = $"The following selected bill IDs do not have a DocumentType assigned: {string.Join(',', billsWithNullDocType)}. Please tag them before merging."
                    };

                // --- NEW: enforce that RecordStatus == "Tagged" for ALL selected bills ---
                int? requiredStatusId = await _context.Codes
                    .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "Tagged" && c.IsActive && !c.IsDelete)
                    .Select(c => (int?)c.CodeID)
                    .FirstOrDefaultAsync();

                if (requiredStatusId == null)
                {
                    return new MergeResult
                    {
                        Success = false,
                        Message = "Configuration error: RecordStatus 'Tagged' not found in Codes table."
                    };
                }

                var notNew = bills.Where(b => b.RecordStatusID != requiredStatusId.Value).Select(b => b.BillID).ToList();
                if (notNew.Any())
                {
                    return new MergeResult
                    {
                        Success = false,
                        Message = $"Only bills with RecordStatus 'Tagged' may be merged. The following bill IDs are not in 'Tagged': {string.Join(',', notNew)}"
                    };
                }

                // Ensure all selected DocumentTypeIDs are same (defensive)
                var distinctDocTypes = bills.Select(b => b.DocumentTypeID).Distinct().ToList();
                if (distinctDocTypes.Count > 1)
                {
                    string ids = string.Join(", ", distinctDocTypes.Select(d => d?.ToString() ?? "NULL"));
                    return new MergeResult
                    {
                        Success = false,
                        Message = $"Selected bills have different DocumentTypeIDs ({ids}). Please select bills with the same document type."
                    };
                }

                int? finalDocumentTypeId = distinctDocTypes.FirstOrDefault();
                if (finalDocumentTypeId == null)
                    return new MergeResult { Success = false, Message = "Cannot determine document type for selected bills." };

                if (documentTypeId > 0 && finalDocumentTypeId.Value != documentTypeId)
                {
                    return new MergeResult { Success = false, Message = "The provided documentTypeId does not match the selected bills' document type." };
                }

                // Fetch CodeValue for file naming
                string docTypeValue = "DOC";
                var codeEntry = await _context.Codes
                    .Where(c => c.CodeID == finalDocumentTypeId.Value && c.CodeType == "DocumentType" && c.IsActive && !c.IsDelete)
                    .Select(c => c.CodeValue)
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrWhiteSpace(codeEntry)) docTypeValue = codeEntry;

                // Prepare output filename
                var ts = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                string outFilename = $"{Sanitize(docTypeValue)}_{memberId}_{ts}_{Guid.NewGuid():N}.pdf";
                string outFilePath = Path.Combine(resolvedVaultPath, outFilename);

                // Merge files (existing logic kept)
                using (var outDoc = new PdfDocument())
                {
                    foreach (var bill in bills)
                    {
                        if (string.IsNullOrWhiteSpace(bill.FileName)) continue;

                        byte[] fileBytes = null;

                        // Try provided billStoragePath first
                        if (!string.IsNullOrWhiteSpace(billStoragePath))
                        {
                            var file1 = Path.Combine(billStoragePath, bill.FileName);
                            if (File.Exists(file1)) fileBytes = await File.ReadAllBytesAsync(file1);
                        }

                        // Try wwwroot/Bills
                        if (fileBytes == null)
                        {
                            var file2 = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "Bills", bill.FileName);
                            if (File.Exists(file2)) fileBytes = await File.ReadAllBytesAsync(file2);
                        }

                        if (fileBytes == null) continue;

                        if (IsPdf(fileBytes))
                        {
                            using var ms = new MemoryStream(fileBytes);
                            var pdf = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
                            for (int p = 0; p < pdf.PageCount; p++)
                                outDoc.AddPage(pdf.Pages[p]);
                        }
                        else
                        {
                            try
                            {
                                using var msImg = new MemoryStream(fileBytes);
                                using var img = SixLabors.ImageSharp.Image.Load<Rgba32>(msImg);
                                double dpiX = img.Metadata.HorizontalResolution; if (dpiX <= 0) dpiX = 96;
                                double dpiY = img.Metadata.VerticalResolution; if (dpiY <= 0) dpiY = dpiX;
                                double widthPt = img.Width * 72.0 / dpiX;
                                double heightPt = img.Height * 72.0 / dpiY;

                                var page = outDoc.AddPage();
                                page.Width = XUnit.FromPoint(widthPt);
                                page.Height = XUnit.FromPoint(heightPt);

                                using var gfx = XGraphics.FromPdfPage(page);
                                using var xImg = XImage.FromStream(() => new MemoryStream(fileBytes));
                                gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Image conversion error for bill {bill.FileName}: {ex}");
                                continue;
                            }
                        }
                    }

                    if (outDoc.PageCount == 0)
                        return new MergeResult { Success = false, Message = "Merge produced no output pages." };

                    using var fs = new FileStream(outFilePath, FileMode.Create, FileAccess.Write);
                    outDoc.Save(fs);
                }

                // DB transaction: insert vault + mark bills closed
                using (var transaction = await _context.Database.BeginTransactionAsync())
                {
                    try
                    {
                        // Get Open status code for vault
                        int? openRecordStatusId = await _context.Codes
                            .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "Open" && c.IsActive && !c.IsDelete)
                            .Select(c => (int?)c.CodeID)
                            .FirstOrDefaultAsync();

                        if (openRecordStatusId == null)
                            return new MergeResult { Success = false, Message = "RecordStatus 'Open' is not configured in Codes table." };

                        // Create MemberVault record
                        var vault = new MemberVault
                        {
                            MemberID = memberId,
                            DocumentTypeID = finalDocumentTypeId.Value,
                            DocumentURL = outFilename,
                            AddDate = DateTime.UtcNow,
                            ModifiedDate = DateTime.UtcNow,
                           


                            AddedBy = currentUserId,
                            ModifiedBy = currentUserId,


                            IsActive = true,







                          IsDelete = false,
                            RecordStatusID = openRecordStatusId.Value,
                            DateOfService = bills.Min(b => b.DateOfService) 
                        };

                        _context.MemberVault.Add(vault);
                        await _context.SaveChangesAsync(); // vault.MemVaultID assigned

                        // Get Close status code for bills
                        int? closeRecordStatusId = await _context.Codes
                            .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "Close" && c.IsActive && !c.IsDelete)
                            .Select(c => (int?)c.CodeID)
                            .FirstOrDefaultAsync();

                        if (closeRecordStatusId == null)
                            throw new InvalidOperationException("RecordStatus 'Close' is not configured in Codes table.");

                        // Update selected bills
                        foreach (var bill in bills)
                        {
                            bill.RecordStatusID = closeRecordStatusId.Value;
                            bill.IsActive= false;
                            bill.ModifiedDate = DateTime.UtcNow;
                            // bill.ModifiedBy = _currentUserService.UserId; // assign nullable directly
                            bill.ModifiedBy = currentUserId;
                            bill.MemVaultID= vault.MemVaultID;
                            // Set MemVaultID on Bill if property exists in EF metadata
                            var entry = _context.Entry(bill);
                            var memVaultProp = entry.Properties.FirstOrDefault(p => p.Metadata.Name.Equals("MemVaultID", StringComparison.OrdinalIgnoreCase));
                            if (memVaultProp != null)
                                memVaultProp.CurrentValue = vault.MemVaultID;
                        }

                        await _context.SaveChangesAsync();

                        await transaction.CommitAsync();

                        // Build public URL
                        string baseUrl = $"{request.Scheme}://{request.Host}";
                        string fileUrl = $"{baseUrl}/api/MemberVault/document/{Uri.EscapeDataString(outFilename)}";

                        return new MergeResult
                        {
                            Success = true,
                            FileUrl = fileUrl,
                            Message = "Merged PDF created and source bills marked as closed.",
                            MemVaultID = vault.MemVaultID,
                            DocumentTypeName = docTypeValue
                        };
                    }
                    catch (Exception exTx)
                    {
                        await transaction.RollbackAsync();

                        // Try delete file created earlier
                        try { if (File.Exists(outFilePath)) File.Delete(outFilePath); } catch { /* ignore */ }

                        // Build a detailed debug message (dev only)
                        string inner = exTx.InnerException?.Message ?? exTx.Message;
                        if (exTx is Microsoft.EntityFrameworkCore.DbUpdateException dbEx)
                        {
                            // include entries info
                            try
                            {
                                var entries = string.Join(", ", dbEx.Entries.Select(e => e.Entity.GetType().Name));
                                inner += $" | DbUpdate entries: {entries}";
                            }
                            catch { }
                        }
                        // You can also include stack trace if needed:
                        inner += $" | Stack: {exTx.StackTrace}";

                        return new MergeResult
                        {
                            Success = false,
                            Message = $"Transaction failed: {inner}"
                        };
                    }

                }
            }
            catch (Exception ex)
            {
                return new MergeResult { Success = false, Message = $"Error: {ex.Message}" };
            }
        }


        // Helper to try to present bill id when FileName absent (uses reflection fallback)
        private string GetBillIdSafe(object bill)
        {
            try
            {
                var entry = _context.Entry(bill);
                var idProp = entry.Properties.FirstOrDefault(p => p.Metadata.IsPrimaryKey());
                if (idProp != null && idProp.CurrentValue != null)
                    return idProp.CurrentValue.ToString();
            }
            catch { }
            return "Unknown";
        }

        private bool IsPdf(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return false;
            return bytes[0] == (byte)'%' &&
                   bytes[1] == (byte)'P' &&
                   bytes[2] == (byte)'D' &&
                   bytes[3] == (byte)'F';
        }

        private string Sanitize(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "DOC";
            foreach (var c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '-');
            return s.Replace(" ", "_");
        }

        public async Task<IEnumerable<MemberVaultDTO>> GetEnvelopeByMemberIDAsync(int memberId, HttpRequest request, string storagePath)
        {
            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

            var query = from b in _context.MemberVault
                        where b.MemberID == memberId && !b.IsDelete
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
                                          : $"{baseUrl}/api/MemberVault/Envelope/{Uri.EscapeDataString(b.DocumentURL)}",
                            AddDate = b.AddDate,
                            ModifiedDate = b.ModifiedDate,
                            DateOfService = b.DateOfService,
                            IsActive = b.IsActive,
                            Message = "Bill fetched successfully",
                            Status = "Success"
                        };

            var result = await query.ToListAsync();
            return result;
        }

        public async Task<MemberVault> GetMemberVaultByIdAsync(int memVaultID)
        {
            return await _context.MemberVault
                .Include(mv => mv.DocumentType)
                .FirstOrDefaultAsync(mv => mv.MemVaultID == memVaultID && !mv.IsDelete);
        }

        public async Task UpdateMemberVaultAsync(MemberVault memberVault)
        {
            _context.MemberVault.Update(memberVault);
            await _context.SaveChangesAsync();
        }
    }
}
