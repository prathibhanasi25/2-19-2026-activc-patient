using InsuranceClaimsAPI.DTO;

namespace InsuranceClaimsAPI.Services
{
    public interface IRolePermissionService
    {
        Task<List<PageDto>> GetPagesAsync();
        Task<List<ActionDto>> GetActionsAsync();

        Task<List<RolePermissionDto>> GetRolePermissionsAsync(int roleId);

        Task<bool> SaveRolePermissionAsync(RolePermissionDto dto);
    }

}
