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
    public class RolePermissionService : IRolePermissionService
    {
        private readonly ApplicationDbContext _context;

        public RolePermissionService(ApplicationDbContext context)
        {
            _context = context;
        }

        // 🔹 Pages
        public async Task<List<PageDto>> GetPagesAsync()
        {
            return await _context.RolePermissionPage
                .Where(x => x.IsActive)
                .Select(x => new PageDto
                {
                    PageID = x.PageID,
                    PageCode = x.PageCode,
                    PageName = x.PageName
                })
                .ToListAsync();
        }

        // 🔹 Actions
        public async Task<List<ActionDto>> GetActionsAsync()
        {
            return await _context.RolePermissionAction
                .Where(x => x.IsActive)
                .Select(x => new ActionDto
                {
                    ActionID = x.ActionID,
                    ActionCode = x.ActionCode,
                    ActionName = x.ActionName
                })
                .ToListAsync();
        }

        // 🔹 Get permissions by role
        public async Task<List<RolePermissionDto>> GetRolePermissionsAsync(int roleId)
        {
            return await _context.RolePermissionActivePatient
                .Where(x => x.RoleID == roleId)
                .Select(x => new RolePermissionDto
                {
                    RoleID = x.RoleID,
                    PageID = x.PageID,
                    ActionID = x.ActionID,
                   // IsAllowed = x.IsAllowed ?? false,   // ✅ NULL SAFE
                    CreatedBy = x.CreatedBy
                })
                .AsNoTracking()
                .ToListAsync();
        }


        // 🔹 Save / Update permission
        public async Task<bool> SaveRolePermissionAsync(RolePermissionDto dto)
        {
            if (!dto.RoleID.HasValue || !dto.PageID.HasValue || !dto.ActionID.HasValue)
                throw new ArgumentException("Invalid permission data");

            var roleId = dto.RoleID.Value;
            var pageId = dto.PageID.Value;
            var actionId = dto.ActionID.Value;

            var existing = await _context.RolePermissionActivePatient
                .FirstOrDefaultAsync(x =>
                    x.RoleID == roleId &&
                    x.PageID == pageId &&
                    x.ActionID == actionId);

            if (existing != null)
            {
                existing.IsAllowed = dto.IsAllowed;
            }
            else
            {
                _context.RolePermissionActivePatient.Add(new RolePermissionActivePatient
                {
                    RoleID = roleId,
                    PageID = pageId,
                    ActionID = actionId,
                    IsAllowed = dto.IsAllowed,
                    CreatedDate = DateTime.UtcNow,
                    CreatedBy = dto.CreatedBy ?? roleId // fallback
                });
            }

            await _context.SaveChangesAsync();
            return true;
        }

    }

}
