using System.Security.Claims;

namespace InsuranceClaimsAPI.Services
{
    public class CurrentUserService : ICurrentUserService
    {
        private readonly IHttpContextAccessor _context;

        public CurrentUserService(IHttpContextAccessor context)
        {
            _context = context;
        }
        public int? UserId
        {
            get
            {
                var user = _context.HttpContext?.User;

                if (user?.Identity?.IsAuthenticated != true)
                    return null;

                var id = user.FindFirstValue(ClaimTypes.NameIdentifier)
                         ?? user.FindFirst("UserID")?.Value
                         ?? user.FindFirst("sub")?.Value;

                return int.TryParse(id, out int userId) ? userId : null;
            }
        }

    }
}
