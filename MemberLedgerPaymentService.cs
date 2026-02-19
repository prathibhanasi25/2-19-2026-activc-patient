using InsuranceClaimsAPI.Data;
using InsuranceClaimsAPI.DTO;

using InsuranceClaimsAPI.Models;
using Microsoft.EntityFrameworkCore;
using System;

namespace InsuranceClaimsAPI.Services
{
    public class MemberLedgerPaymentService : IMemberLedgerPaymentService
    {
        private readonly ApplicationDbContext _context;
        private readonly ICurrentUserService _currentUser;
        public MemberLedgerPaymentService(ApplicationDbContext context, ICurrentUserService currentUser)
        {
            _context = context;
            _currentUser = currentUser;
        }
        public async Task<IEnumerable<GetMemberLedgerPaymentDto>> GetByMemLedIdAsync(int memLedId)
        {
            return await _context.MemberLedgerPayment
                .AsNoTracking()
                .Where(p => p.MemLedID == memLedId && !p.IsDelete)
                .OrderByDescending(p => p.PaidDate)
                .Select(p => new GetMemberLedgerPaymentDto
                {
                    PaymentID = p.PaymentID,
                    MemLedID = p.MemLedID,
                    PaidDate = p.PaidDate,
                    Amount = p.Amount,
                    Notes = p.Notes,
                    PaymentMethodID = p.PaymentMethodID,
                    AddDate = p.AddDate,
                    AddedBy = p.AddedBy,
                    ModifiedDate = p.ModifiedDate,
                    ModifiedBy = p.ModifiedBy,
                    IsActive = p.IsActive,
                    IsDelete = p.IsDelete
                })
                .ToListAsync();
        }
        public async Task<GetMemberLedgerPaymentDto> CreateAsync(
    MemberLedgerPaymentCreateDto dto)
        {
            int? currentUserId = _currentUser.UserId;
            var entity = new MemberLedgerPayment
            {
                MemLedID = dto.MemLedID,
                PaidDate = dto.PaidDate,
                Amount = dto.Amount,
                Notes = dto.Notes,
                PaymentMethodID = dto.PaymentMethodID,
                AddedBy = currentUserId,
                AddDate = DateTime.UtcNow,
                IsActive = true,
                IsDelete = false
            };

            _context.MemberLedgerPayment.Add(entity);
            await _context.SaveChangesAsync();

            // Return mapped DTO directly (no GetById)
            return new GetMemberLedgerPaymentDto
            {
                PaymentID = entity.PaymentID,
                MemLedID = entity.MemLedID,
                PaidDate = entity.PaidDate,
                Amount = entity.Amount,
                Notes = entity.Notes,
                PaymentMethodID = entity.PaymentMethodID,
                AddDate = entity.AddDate,
                AddedBy = entity.AddedBy,
                IsActive = entity.IsActive,
                IsDelete = entity.IsDelete
            };
        }
        public async Task<GetMemberLedgerPaymentDto?> UpdateAsync(
            MemberLedgerPaymentUpdateDto dto)
        {
            int? currentUserId = _currentUser.UserId;
            var entity = await _context.MemberLedgerPayment
                .FirstOrDefaultAsync(p => p.PaymentID == dto.PaymentID && !p.IsDelete);

            if (entity == null)
                return null;

            entity.PaidDate = dto.PaidDate;
            entity.Amount = dto.Amount;
            entity.Notes = dto.Notes;
            entity.PaymentMethodID = dto.PaymentMethodID;
            entity.ModifiedBy = currentUserId;
            entity.ModifiedDate = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            return new GetMemberLedgerPaymentDto
            {
                PaymentID = entity.PaymentID,
                MemLedID = entity.MemLedID,
                PaidDate = entity.PaidDate,
                Amount = entity.Amount,
                Notes = entity.Notes,
                PaymentMethodID = entity.PaymentMethodID,
                AddDate = entity.AddDate,
                AddedBy = entity.AddedBy,
                ModifiedDate = entity.ModifiedDate,
                ModifiedBy = entity.ModifiedBy,
                IsActive = entity.IsActive,
                IsDelete = entity.IsDelete
            };
        }

        public async Task<bool> DeleteAsync(int paymentId, int deletedBy)
        {
            int? currentUserId = _currentUser.UserId;
            var entity = await _context.MemberLedgerPayment
                .FirstOrDefaultAsync(p => p.PaymentID == paymentId && !p.IsDelete);

            if (entity == null)
                return false;

            entity.IsDelete = true;
            entity.IsActive = false;
            entity.ModifiedBy = currentUserId;
            entity.ModifiedDate = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return true;
        }


    }
}
