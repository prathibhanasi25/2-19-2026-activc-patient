using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;
using InsuranceClaimsAPI.Models;
using Microsoft.EntityFrameworkCore;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace InsuranceClaimsAPI.Services
{
    public class BillService : IBillService
    {
        private readonly ApplicationDbContext _context;
        private readonly ICurrentUserService _currentUserService;

        private readonly IConfiguration _configuration;

        public BillService(ApplicationDbContext context, IConfiguration configuration, ICurrentUserService currentUserService)
        {
            _context = context;

            _configuration = configuration;
            _currentUserService = currentUserService;

        }
      /*  public async Task<BillUploadDTO> UploadBillAsync(BillUploadDTO billDto, string storagePath, HttpRequest request)
        {
            if (billDto == null)
                return new BillUploadDTO { Message = "Request is null", Status = "Error" };

            if (billDto.BillFile == null || billDto.BillFile.Length == 0)
                return new BillUploadDTO { Message = "No file provided", Status = "Error" };

            // Optional: validate file size (example: 10 MB)
            const long maxFileSize = 10 * 1024 * 1024;
            if (billDto.BillFile.Length > maxFileSize)
                return new BillUploadDTO { Message = "File too large", Status = "Error" };

            // Optional: allowed extensions
            var allowedExt = new[] { ".pdf", ".jpg", ".jpeg", ".png" };
            var origName = Path.GetFileName(billDto.BillFile.FileName) ?? "upload";
            var extension = Path.GetExtension(origName).ToLowerInvariant();
            if (!allowedExt.Contains(extension))
                return new BillUploadDTO { Message = "File type not allowed", Status = "Error" };

            try
            {
                // Resolve "New" status id (use FirstOrDefaultAsync then check)
                int recordStatusId = await _context.Codes
                    .Where(c => c.CodeType == "RecordStatus" && c.CodeValue == "New")
                    .Select(c => c.CodeID)
                    .FirstOrDefaultAsync();

                if (recordStatusId == 0)
                    return new BillUploadDTO { Message = "RecordStatus 'New' not configured", Status = "Error" };

                // Validate member exists and is active
                var member = await _context.Member
                    .FirstOrDefaultAsync(m => m.MemberID == billDto.MemberID && m.IsActive);

                if (member == null)
                    return new BillUploadDTO { Message = "Invalid Member ID", Status = "Error" };

                // Ensure storage folder exists
                if (!Directory.Exists(storagePath))
                    Directory.CreateDirectory(storagePath);

                // Build safe filename (GUID + extension)
                var safeFileName = $"{Guid.NewGuid():N}{extension}";
                var filePath = Path.Combine(storagePath, safeFileName);

                // Save file to disk
                await using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await billDto.BillFile.CopyToAsync(stream);
                }

                // Build base URL including PathBase (if app hosted under virtual directory)
                var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

                // Persist DB record
                var bill = new Bill
                {
                    MemberID = billDto.MemberID,
                    UploadedByUserID = _currentUserService?.UserId ?? billDto.UploadedByUserID, // prefer current user if available
                    FileName = safeFileName,
                    FileType = extension?.TrimStart('.') ?? string.Empty,

                    // Map optional incoming fields if provided
                    FromDate = billDto.FromDate,
                    ToDate = billDto.ToDate,

                    DocumentTypeID = billDto.DocumentTypeID,

                    UploadedAt = DateTime.UtcNow,
                    IsActive = true,   // you may want to force true
                    IsDelete = billDto.IsDelete,   // you may want to force false
                    RecordStatusID = recordStatusId
                };

                _context.Bills.Add(bill);
                await _context.SaveChangesAsync();

                // Return DTO with persisted values
                return new BillUploadDTO
                {
                    BillID = bill.BillID,
                    MemberID = bill.MemberID,
                    UploadedByUserID = bill.UploadedByUserID,
                    FileName = bill.FileName,
                    FileType = bill.FileType,
                    FromDate = bill.FromDate,
                    ToDate = bill.ToDate,
                    UploadedAt = bill.UploadedAt,
                    DocumentTypeID = bill.DocumentTypeID,
                    RecordStatusID = bill.RecordStatusID,
                    FileUrl = string.IsNullOrEmpty(bill.FileName) ? null : $"{baseUrl}/api/Bill/billphoto/{bill.FileName}",
                    Message = "Bill uploaded successfully",
                    Status = "Success"
                };
            }
            catch (Exception ex)
            {
                // In production, log the exception and return a generic message
                return new BillUploadDTO
                {
                    Message = $"Error saving bill: {ex.Message}",
                    Status = "Error"
                };
            }
        }*/



        public async Task<IEnumerable<BillDTO>> GetBillsByMemberAsync_updatetags(int memberId, HttpRequest request, string storagePath)
        {
            int newRecordsStatusId = await _context.Codes
   .Where(x => x.CodeType == "RecordStatus"
            && x.CodeValue == "New"
            && x.IsActive)
   .Select(x => x.CodeID)
   .FirstOrDefaultAsync();

            if (newRecordsStatusId == 0)
                throw new Exception("RecordStatus 'New' not configured in Codes table.");

            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";

            var query = from b in _context.Bills
                        where b.MemberID == memberId && !b.IsDelete && b.IsActive //&& b.RecordStatusID == newRecordsStatusId
                        orderby b.UploadedAt descending
                        join c in _context.Codes on b.DocumentTypeID equals c.CodeID into gj
                        from c in gj.DefaultIfEmpty()
                        select new BillDTO
                        {
                            BillID = b.BillID,
                            MemberID = b.MemberID,
                            UploadedByUserID = b.UploadedByUserID,
                            FileName = b.FileName,
                            FileType = b.FileType,
                            FromDate = b.FromDate,
                            IsActive = b.IsActive,
                            IsDelete = b.IsDelete,
                            IsImportant = b.IsImportant,
                            ToDate = b.ToDate,
                            DateOfService = b.DateOfService,
                            DocumentTypeID = b.DocumentTypeID,
                            RecordStatusID = b.RecordStatusID,



                            DocumentTypeValue = c != null ? c.CodeValue : string.Empty,
                            FileUrl = string.IsNullOrEmpty(b.FileName)
                                      ? null
                                      : $"{baseUrl}/api/Bill/billphoto/{b.FileName}",
                            Message = "Bill fetched successfully for tagging",
                            Status = "Success"
                        };

            var result = await query.ToListAsync();
            return result;
        }

       

        public async Task<BillUpdateResult> UpdateBillTagsAsync(UpdateBillTagsDto dto)
        {
            if (dto == null)
                return new BillUpdateResult { Success = false, Message = "Request is null." };

            // Load RecordStatus codes
            var codes = await _context.Codes
                .Where(c => c.CodeType == "RecordStatus" &&
                            (c.CodeValue == "New" || c.CodeValue == "Tagged"))
                .ToListAsync();

            var newStatus = codes.FirstOrDefault(c => c.CodeValue == "New")?.CodeID;
            var taggedStatus = codes.FirstOrDefault(c => c.CodeValue == "Tagged")?.CodeID;

            if (newStatus == null || taggedStatus == null)
                return new BillUpdateResult { Success = false, Message = "RecordStatus codes missing." };

            // ✅ Fetch bill regardless of status
            var bill = await _context.Bills
                .FirstOrDefaultAsync(b => b.BillID == dto.BillID);

            if (bill == null)
                return new BillUpdateResult { Success = false, Message = "Bill not found." };

            // ❌ Block invalid states
            if (bill.RecordStatusID != newStatus && bill.RecordStatusID != taggedStatus)
                return new BillUpdateResult
                {
                    Success = false,
                    Message = "Bill cannot be tagged in its current status."
                };

            // ✅ Update tag fields
            bill.IsActive = dto.IsActive;
            bill.IsDelete = dto.IsDelete;
            bill.DateOfService = dto.DateOfService;
            bill.DocumentTypeID = dto.DocumentTypeID;
            bill.IsImportant = dto.IsImportant;

            // ✅ Status transition
            if (bill.RecordStatusID == newStatus)
                bill.RecordStatusID = taggedStatus.Value;
            // if already Tagged → keep as Tagged

            // Audit
            bill.ModifiedBy = _currentUserService.UserId;
            bill.ModifiedDate = DateTime.UtcNow;

            try
            {
                await _context.SaveChangesAsync();
                return new BillUpdateResult
                {
                    Success = true,
                    Message = bill.RecordStatusID == taggedStatus
                        ? "Bill tagged/updated successfully."
                        : "Bill updated successfully."
                };
            }
            catch
            {
                return new BillUpdateResult
                {
                    Success = false,
                    Message = "Failed to save changes to the database."
                };
            }
        }

        public async Task<BillUpdateResult> UpdateBillImageAsync(UpdateBillImageDto dto, string storagePath)
        {
            if (dto == null)
                return new BillUpdateResult { Success = false, Message = "Request is null." };

            if (dto.ImageFile == null || dto.ImageFile.Length == 0)
                return new BillUpdateResult { Success = false, Message = "No image file provided." };

            if (dto.BillID <= 0)
                return new BillUpdateResult { Success = false, Message = "Invalid Bill ID." };

            try
            {
                // Fetch the bill by BillID where IsDelete == false
                var bill = await _context.Bills
                    .FirstOrDefaultAsync(b => b.BillID == dto.BillID && !b.IsDelete);

                if (bill == null)
                    return new BillUpdateResult { Success = false, Message = "Bill not found or has been deleted." };

                // Validate file extension
                var allowedExt = new[] { ".jpg", ".jpeg", ".png", ".pdf" };
                var originalFileName = Path.GetFileName(dto.ImageFile.FileName) ?? "image";
                var fileExtension = Path.GetExtension(originalFileName).ToLowerInvariant();

                if (!allowedExt.Contains(fileExtension))
                    return new BillUpdateResult { Success = false, Message = "File type not allowed. Only JPG, JPEG, PNG, and PDF are supported." };

                // Ensure storage directory exists
                if (!Directory.Exists(storagePath))
                    Directory.CreateDirectory(storagePath);

                // Delete old file if it exists (replace existing file, don't create new one)
                if (!string.IsNullOrEmpty(bill.FileName))
                {
                    var oldFilePath = Path.Combine(storagePath, bill.FileName);
                    if (System.IO.File.Exists(oldFilePath))
                    {
                        try
                        {
                            System.IO.File.Delete(oldFilePath);
                        }
                        catch
                        {
                            // Log but don't fail if old file can't be deleted
                        }
                    }
                }

                // Use the existing filename (keep same filename, just replace the file)
                var fileName = bill.FileName;
                if (string.IsNullOrEmpty(fileName))
                {
                    // Only generate new filename if bill doesn't have one
                    var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                    fileName = $"BILL_{dto.BillID}_{timestamp}{fileExtension}";
                }
                else
                {
                    // Preserve the existing filename but update extension if needed
                    var existingExtension = Path.GetExtension(fileName);
                    if (!existingExtension.Equals(fileExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        // If extension changed, update it
                        fileName = Path.ChangeExtension(fileName, fileExtension);
                    }
                }

                // Ensure fileName is not empty and within length limits (required field, max 255 chars)
                if (string.IsNullOrEmpty(fileName))
                {
                    return new BillUpdateResult { Success = false, Message = "Invalid filename generated." };
                }
                
                if (fileName.Length > 255)
                {
                    // Truncate filename if too long, preserving extension
                    var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
                    var ext = Path.GetExtension(fileName);
                    var maxNameLength = 255 - ext.Length;
                    if (maxNameLength > 0)
                    {
                        fileName = nameWithoutExt.Substring(0, Math.Min(nameWithoutExt.Length, maxNameLength)) + ext;
                    }
                    else
                    {
                        return new BillUpdateResult { Success = false, Message = "Filename too long even after truncation." };
                    }
                }

                var filePath = Path.Combine(storagePath, fileName);

                // Save the file to disk first
                await using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await dto.ImageFile.CopyToAsync(stream);
                }

                // Only update database after file is successfully written
                // Update the tracked entity
                var fileType = fileExtension.TrimStart('.');
                if (string.IsNullOrEmpty(fileType))
                {
                    fileType = "jpg"; // Default to jpg if extension is empty
                }
                
                // Ensure fileType doesn't exceed 50 characters (database constraint)
                if (fileType.Length > 50)
                {
                    fileType = fileType.Substring(0, 50);
                }
                
                // Validate required fields before updating
                if (string.IsNullOrEmpty(fileName))
                {
                    return new BillUpdateResult { Success = false, Message = "FileName cannot be empty." };
                }
                if (string.IsNullOrEmpty(fileType))
                {
                    return new BillUpdateResult { Success = false, Message = "FileType cannot be empty." };
                }
                
                // Log the values we're about to set
                System.Diagnostics.Debug.WriteLine($"Updating Bill ID: {bill.BillID}");
                System.Diagnostics.Debug.WriteLine($"FileName: {fileName} (Length: {fileName.Length})");
                System.Diagnostics.Debug.WriteLine($"FileType: {fileType} (Length: {fileType.Length})");
                System.Diagnostics.Debug.WriteLine($"CurrentUserService.UserId: {_currentUserService?.UserId}");
                System.Diagnostics.Debug.WriteLine($"dto.ModifiedBy: {dto.ModifiedBy}");
                
                bill.FileName = fileName;
                bill.FileType = fileType;
                
                // Use current user service if available, otherwise use dto.ModifiedBy, fallback to null
                // Only set ModifiedBy if it's a valid user ID (avoid foreign key constraint violations)
                int? modifiedByValue = null;
                try
                {
                    if (_currentUserService?.UserId.HasValue == true)
                    {
                        modifiedByValue = _currentUserService.UserId;
                        System.Diagnostics.Debug.WriteLine($"Using CurrentUserService.UserId: {modifiedByValue}");
                    }
                    else if (dto.ModifiedBy > 0)
                    {
                        // Verify the user exists before setting ModifiedBy to avoid FK constraint violation
                        var userExists = await _context.User.AnyAsync(u => u.UserID == dto.ModifiedBy);
                        modifiedByValue = userExists ? dto.ModifiedBy : null;
                        System.Diagnostics.Debug.WriteLine($"User {dto.ModifiedBy} exists: {userExists}, setting ModifiedBy to: {modifiedByValue}");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("No valid ModifiedBy value, setting to null");
                    }
                }
                catch (Exception userCheckEx)
                {
                    System.Diagnostics.Debug.WriteLine($"Error checking user: {userCheckEx.Message}");
                    modifiedByValue = null;
                }
                
                bill.ModifiedBy = modifiedByValue;
                bill.ModifiedDate = DateTime.UtcNow;
                
                System.Diagnostics.Debug.WriteLine($"Final ModifiedBy value: {modifiedByValue}");

                // Explicitly mark entity as modified to ensure EF tracks changes
                _context.Bills.Update(bill);
                
                // Check entity state before saving
                var entry = _context.Entry(bill);
                System.Diagnostics.Debug.WriteLine($"Entity State before SaveChanges: {entry.State}");
                var modifiedProps = entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList();
                System.Diagnostics.Debug.WriteLine($"Modified Properties: {string.Join(", ", modifiedProps)}");
                
                // Save changes to database
                await _context.SaveChangesAsync();
                
                System.Diagnostics.Debug.WriteLine("SaveChangesAsync completed successfully");

                return new BillUpdateResult
                {
                    Success = true,
                    Message = "Bill image updated successfully."
                };
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException concurrencyEx)
            {
                // Handle concurrency exceptions first (most specific)
                var errorMessage = "Concurrency error: " + concurrencyEx.Message;
                if (concurrencyEx.InnerException != null)
                {
                    errorMessage += $" | Inner: {concurrencyEx.InnerException.Message}";
                }
                
                System.Diagnostics.Debug.WriteLine($"DbUpdateConcurrencyException: {concurrencyEx}");
                
                return new BillUpdateResult
                {
                    Success = false,
                    Message = $"Concurrency error updating bill image: {errorMessage}"
                };
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException dbEx)
            {
                // Handle database update exceptions (less specific than concurrency)
                var errorMessage = "Database update error: " + dbEx.Message;
                var innerEx = dbEx.InnerException;
                var depth = 0;
                
                // Recursively get all inner exceptions
                while (innerEx != null && depth < 5)
                {
                    errorMessage += $" | Inner[{depth}]: {innerEx.GetType().Name}: {innerEx.Message}";
                    innerEx = innerEx.InnerException;
                    depth++;
                }
                
                // Try to get entries information
                try
                {
                    if (dbEx.Entries != null && dbEx.Entries.Any())
                    {
                        var entriesInfo = string.Join(", ", dbEx.Entries.Select(e => 
                            $"{e.Entity.GetType().Name} (State: {e.State})"));
                        errorMessage += $" | Entries: [{entriesInfo}]";
                    }
                }
                catch { }
                
                // Log full exception for debugging
                System.Diagnostics.Debug.WriteLine($"DbUpdateException: {dbEx}");
                System.Diagnostics.Debug.WriteLine($"StackTrace: {dbEx.StackTrace}");
                
                return new BillUpdateResult
                {
                    Success = false,
                    Message = $"Database error updating bill image: {errorMessage}"
                };
            }
            catch (Exception ex)
            {
                // Get inner exception details for better error reporting
                var errorMessage = $"Exception ({ex.GetType().Name}): {ex.Message}";
                var innerEx = ex.InnerException;
                var depth = 0;
                
                while (innerEx != null && depth < 5)
                {
                    errorMessage += $" | Inner[{depth}]: {innerEx.GetType().Name}: {innerEx.Message}";
                    innerEx = innerEx.InnerException;
                    depth++;
                }
                
                // Log full exception for debugging
                System.Diagnostics.Debug.WriteLine($"Exception in UpdateBillImageAsync: {ex}");
                System.Diagnostics.Debug.WriteLine($"StackTrace: {ex.StackTrace}");
                
                return new BillUpdateResult
                {
                    Success = false,
                    Message = $"Error updating bill image: {errorMessage}"
                };
            }
        }

        public async Task<BillUpdateResult> ToggleBillImportantAsync(int billId)
        {
            if (billId <= 0)
                return new BillUpdateResult { Success = false, Message = "Invalid Bill ID." };

            try
            {
                var bill = await _context.Bills
                    .FirstOrDefaultAsync(b => b.BillID == billId);

                if (bill == null)
                    return new BillUpdateResult { Success = false, Message = "Bill not found." };

                // Toggle IsImportant
                bill.IsImportant = !bill.IsImportant;
                bill.ModifiedBy = _currentUserService.UserId;
                bill.ModifiedDate = DateTime.UtcNow;

                await _context.SaveChangesAsync();

                return new BillUpdateResult
                {
                    Success = true,
                    Message = bill.IsImportant ? "Document marked as important." : "Document unmarked as important."
                };
            }
            catch (Exception ex)
            {
                return new BillUpdateResult
                {
                    Success = false,
                    Message = $"Failed to update document: {ex.Message}"
                };
            }
        }
        

}

}



