using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ProfileBook.API.Data;
using ProfileBook.API.Models;
using Swashbuckle.AspNetCore.Annotations;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace ProfileBook.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _env;

        private bool _initDone = false;
        private HashSet<string> _allowedExtensions = new(StringComparer.OrdinalIgnoreCase);
        private long _maxFileSizeBytes;
        private string _uploadsRelativePath = "uploads/profiles";

        public AuthController(AppDbContext context, IConfiguration configuration, IWebHostEnvironment env)
        {
            _context = context;
            _configuration = configuration;
            _env = env;
        }

        public class RegisterRequest
        {
            [Required] public string Username { get; set; } = null!;
            [Required] public string Password { get; set; } = null!;
            public string? Role { get; set; }
            public string? Email { get; set; }
        }

        public class LoginRequest
        {
            [Required] public string Username { get; set; } = null!;
            [Required] public string Password { get; set; } = null!;
        }

        public class UpdateUserRequest
        {
            [Required] public int UserId { get; set; }
            [Required] public string Username { get; set; } = null!;
            public string? Password { get; set; }
            public string? Role { get; set; }
            public string? Email { get; set; }
            public string? ProfileImage { get; set; }
        }

        public class CreateUserRequest
        {
            [Required] public string Username { get; set; } = null!;
            [Required] public string Password { get; set; } = null!;
            public string Role { get; set; } = "user";
            public string? Email { get; set; }
        }

        public class CreateReportRequest
        {
            public int? ReportedUserId { get; set; }
            public string? ReportedUsername { get; set; }
            public int? ReportedPostId { get; set; }

            [Required]
            [MaxLength(1000)]
            public string Reason { get; set; } = null!;
        }

        public class ReportResponseDto
        {
            public int ReportId { get; set; }
            public int ReportedUserId { get; set; }
            public string? ReportedUsername { get; set; }
            public int ReportingUserId { get; set; }
            public string? ReporterUsername { get; set; }
            public string Reason { get; set; } = null!;
            public DateTime CreatedAt { get; set; }
        }

        private void InitializeUploadSettings()
        {
            var allowed = _configuration.GetValue<string>("Uploads:AllowedExtensions");
            if (string.IsNullOrWhiteSpace(allowed))
            {
                _allowedExtensions = new HashSet<string>(new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" }, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var arr = allowed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                 .Select(x => x.StartsWith('.') ? x : "." + x);
                _allowedExtensions = new HashSet<string>(arr, StringComparer.OrdinalIgnoreCase);
            }

            var maxStr = _configuration.GetValue<string>("Uploads:MaxFileSizeBytes");
            if (!long.TryParse(maxStr, out _maxFileSizeBytes))
                _maxFileSizeBytes = 5 * 1024 * 1024;

            _uploadsRelativePath = _configuration.GetValue<string>("Uploads:ProfilesRelativePath") ?? "uploads/profiles";
        }

        private async Task EnsureInitAsync()
        {
            if (_initDone) return;
            InitializeUploadSettings();

            try
            {
                if (_context.Database.CanConnect())
                {
                    var users = await _context.Users.ToListAsync();
                    var changed = false;
                    foreach (var u in users)
                    {
                        var normalized = NormalizeRole(u.Role);
                        if (normalized != u.Role)
                        {
                            u.Role = normalized;
                            changed = true;
                        }
                    }
                    if (changed) await _context.SaveChangesAsync();
                }
            }
            catch
            {
            }

            _initDone = true;
        }

        private static string NormalizeRole(string? incoming)
        {
            if (string.IsNullOrWhiteSpace(incoming)) return "user";
            var r = incoming.Trim().ToLowerInvariant();
            return r == "admin" ? "admin" : "user";
        }

        [HttpPost("register")]
        [SwaggerOperation(Summary = "Register a new user account (optional profile image)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> Register([FromForm] RegisterRequest request, IFormFile? profileImage)
        {
            await EnsureInitAsync();

            if (await _context.Users.AnyAsync(u => u.Username == request.Username))
                return BadRequest(new { message = "User already exists." });

            var role = NormalizeRole(request.Role);
            string? savedPath = null;

            if (profileImage != null)
            {
                savedPath = await SaveProfileImageAsync(profileImage);
                if (savedPath == null)
                    return BadRequest(new { message = "Invalid profile image." });
            }

            var user = new User
            {
                Username = request.Username,
                Password = request.Password,
                Role = role,
                Email = request.Email,
                ProfileImage = savedPath
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            return Ok(new { message = "User registered successfully.", userId = user.UserId });
        }

        [HttpPost("login")]
        [SwaggerOperation(Summary = "Login and get JWT", Tags = new[] { "User Management" })]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            await EnsureInitAsync();

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == request.Username);
            if (user == null || user.Password != request.Password)
                return Unauthorized(new { message = "Invalid credentials." });

            user.Role = NormalizeRole(user.Role);
            var token = CreateToken(user, out int expiresIn);

            return Ok(new
            {
                token,
                token_type = "Bearer",
                expires_in = expiresIn,
                username = user.Username,
                roles = user.Role,
                email = user.Email,
                profileImageUrl = BuildAbsoluteUrl(user.ProfileImage)
            });
        }

        [Authorize]
        [HttpGet("me")]
        [SwaggerOperation(Summary = "Get logged-in user profile", Tags = new[] { "User Management" })]
        public async Task<IActionResult> GetProfile()
        {
            await EnsureInitAsync();

            var username = User.Identity?.Name;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null) return NotFound();

            return Ok(new
            {
                user.UserId,
                username = user.Username,
                roles = NormalizeRole(user.Role),
                email = user.Email,
                profileImageUrl = BuildAbsoluteUrl(user.ProfileImage)
            });
        }

        [Authorize(Roles = "admin")]
        [HttpGet("users")]
        [SwaggerOperation(Summary = "List all users (Admin)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> GetAllUsers()
        {
            await EnsureInitAsync();

            var users = await _context.Users.OrderBy(u => u.Username).ToListAsync();
            var result = users.Select(u => new
            {
                u.UserId,
                u.Username,
                role = NormalizeRole(u.Role),
                u.Email,
                profileImageUrl = BuildAbsoluteUrl(u.ProfileImage)
            });

            return Ok(result);
        }

        [Authorize]
        [HttpGet("users/{id:int}")]
        [SwaggerOperation(Summary = "Get user by id. Admins OR the user themselves.", Tags = new[] { "User Management" })]
        public async Task<IActionResult> GetUserById(int id)
        {
            await EnsureInitAsync();

            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            var requester = User.Identity?.Name;
            var isAdmin = User.IsInRole("admin");

            if (!isAdmin && !string.Equals(requester, user.Username, StringComparison.OrdinalIgnoreCase))
                return Forbid();

            return Ok(new
            {
                user.UserId,
                user.Username,
                role = NormalizeRole(user.Role),
                user.Email,
                profileImageUrl = BuildAbsoluteUrl(user.ProfileImage)
            });
        }

        [Authorize(Roles = "admin")]
        [HttpPost("users")]
        [SwaggerOperation(Summary = "Create a new user (Admin) - supports optional profile image", Tags = new[] { "User Management" })]
        public async Task<IActionResult> CreateUser([FromForm] CreateUserRequest req, IFormFile? profileImage)
        {
            await EnsureInitAsync();

            if (await _context.Users.AnyAsync(u => u.Username == req.Username))
                return BadRequest(new { message = "Username already exists." });

            var role = NormalizeRole(req.Role);
            string? savedPath = null;

            if (profileImage != null)
                savedPath = await SaveProfileImageAsync(profileImage);

            var user = new User
            {
                Username = req.Username,
                Password = req.Password,
                Role = role,
                Email = req.Email,
                ProfileImage = savedPath
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                user.UserId,
                user.Username,
                role = user.Role,
                user.Email,
                profileImageUrl = BuildAbsoluteUrl(user.ProfileImage)
            });
        }

        [Authorize]
        [HttpPut("users/{id:int}")]
        [SwaggerOperation(Summary = "Update user (Admin or the user themselves) - supports optional profile image", Tags = new[] { "User Management" })]
        public async Task<IActionResult> UpdateUser(int id, [FromForm] UpdateUserRequest req, IFormFile? profileImage)
        {
            await EnsureInitAsync();

            if (id != req.UserId) return BadRequest(new { message = "Id mismatch." });

            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            var requester = User.Identity?.Name;
            var isAdmin = User.IsInRole("admin");
            if (!isAdmin && !string.Equals(requester, user.Username, StringComparison.OrdinalIgnoreCase))
                return Forbid();

            user.Username = req.Username;
            if (!string.IsNullOrWhiteSpace(req.Password)) user.Password = req.Password;
            if (isAdmin && !string.IsNullOrWhiteSpace(req.Role)) user.Role = NormalizeRole(req.Role);
            user.Email = req.Email;

            if (profileImage != null)
            {
                var newPath = await SaveProfileImageAsync(profileImage);
                if (!string.IsNullOrWhiteSpace(user.ProfileImage)) TryDeletePhysicalFile(user.ProfileImage);
                user.ProfileImage = newPath;
            }
            else
            {
                user.ProfileImage = req.ProfileImage;
            }

            _context.Users.Update(user);
            await _context.SaveChangesAsync();

            return Ok(new { message = "User updated.", profileImageUrl = BuildAbsoluteUrl(user.ProfileImage) });
        }

        [Authorize(Roles = "admin")]
        [HttpDelete("users/{id:int}")]
        [SwaggerOperation(Summary = "Delete a user (Admin only)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> DeleteUser(int id)
        {
            await EnsureInitAsync();

            var user = await _context.Users.FindAsync(id);
            if (user == null) return NotFound();

            if (NormalizeRole(user.Role) == "admin")
            {
                var adminsCount = await _context.Users.CountAsync(u => NormalizeRole(u.Role) == "admin");
                if (adminsCount <= 1)
                    return BadRequest(new { message = "Cannot delete the last admin." });
            }

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var userId = id;

                // This SQL script deletes rows from many potential dependent tables/columns
                // only if the table exists and the expected column exists. Parameter passed as {0}.
                var sql = @"
-- Group members (common columns: UserId, MemberId)
IF OBJECT_ID('dbo.GroupMembers','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.GroupMembers') AND name = 'UserId')
    EXEC sp_executesql N'DELETE FROM dbo.GroupMembers WHERE UserId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.GroupMembers') AND name = 'MemberId')
    EXEC sp_executesql N'DELETE FROM dbo.GroupMembers WHERE MemberId = @id', N'@id int', @id = {0};
END

-- Reports referencing user (reporter / reported)
IF OBJECT_ID('dbo.Reports','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Reports') AND name = 'ReportingUserId')
    EXEC sp_executesql N'DELETE FROM dbo.Reports WHERE ReportingUserId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Reports') AND name = 'ReportedUserId')
    EXEC sp_executesql N'DELETE FROM dbo.Reports WHERE ReportedUserId = @id', N'@id int', @id = {0};
END

-- Comments authored by user
IF OBJECT_ID('dbo.Comments','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Comments') AND name = 'UserId')
    EXEC sp_executesql N'DELETE FROM dbo.Comments WHERE UserId = @id', N'@id int', @id = {0};
END

-- Likes by user (UserId) or likes on user's posts (handled later)
IF OBJECT_ID('dbo.Likes','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Likes') AND name = 'UserId')
    EXEC sp_executesql N'DELETE FROM dbo.Likes WHERE UserId = @id', N'@id int', @id = {0};
END

-- Messages: common columns FromUserId, ToUserId, SenderId, ReceiverId
IF OBJECT_ID('dbo.Messages','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Messages') AND name = 'FromUserId')
    EXEC sp_executesql N'DELETE FROM dbo.Messages WHERE FromUserId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Messages') AND name = 'ToUserId')
    EXEC sp_executesql N'DELETE FROM dbo.Messages WHERE ToUserId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Messages') AND name = 'SenderId')
    EXEC sp_executesql N'DELETE FROM dbo.Messages WHERE SenderId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Messages') AND name = 'ReceiverId')
    EXEC sp_executesql N'DELETE FROM dbo.Messages WHERE ReceiverId = @id', N'@id int', @id = {0};
END

-- Notifications referencing user
IF OBJECT_ID('dbo.Notifications','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Notifications') AND name = 'UserId')
    EXEC sp_executesql N'DELETE FROM dbo.Notifications WHERE UserId = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Notifications') AND name = 'TargetUserId')
    EXEC sp_executesql N'DELETE FROM dbo.Notifications WHERE TargetUserId = @id', N'@id int', @id = {0};
END

-- Posts and related entities
IF OBJECT_ID('dbo.Posts','U') IS NOT NULL
BEGIN
  -- delete comments on posts owned by user
  IF OBJECT_ID('dbo.Comments','U') IS NOT NULL AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Comments') AND name='PostId')
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Posts') AND name='PostId')
    EXEC sp_executesql N'DELETE C FROM dbo.Comments C INNER JOIN dbo.Posts P ON C.PostId = P.PostId WHERE P.UserId = @id', N'@id int', @id = {0};

  -- delete likes on posts owned by user
  IF OBJECT_ID('dbo.Likes','U') IS NOT NULL AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Likes') AND name='PostId')
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Posts') AND name='PostId')
    EXEC sp_executesql N'DELETE L FROM dbo.Likes L INNER JOIN dbo.Posts P2 ON L.PostId = P2.PostId WHERE P2.UserId = @id', N'@id int', @id = {0};

  -- delete the posts themselves
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Posts') AND name='UserId')
    EXEC sp_executesql N'DELETE FROM dbo.Posts WHERE UserId = @id', N'@id int', @id = {0};
END

-- If there are any custom tables that reference user under CreatedBy/OwnerId, attempt to clear them
IF OBJECT_ID('dbo.YourCustomTable','U') IS NOT NULL
BEGIN
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.YourCustomTable') AND name = 'CreatedBy')
    EXEC sp_executesql N'DELETE FROM dbo.YourCustomTable WHERE CreatedBy = @id', N'@id int', @id = {0};
  IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.YourCustomTable') AND name = 'OwnerId')
    EXEC sp_executesql N'DELETE FROM dbo.YourCustomTable WHERE OwnerId = @id', N'@id int', @id = {0};
END
";

                // Execute guarded deletes (EF will bind {0} to userId)
                await _context.Database.ExecuteSqlRawAsync(sql, userId);

                // Remove physical profile image file if present
                if (!string.IsNullOrWhiteSpace(user.ProfileImage))
                {
                    TryDeletePhysicalFile(user.ProfileImage);
                }

                // Remove user row
                _context.Users.Remove(user);
                await _context.SaveChangesAsync();

                await tx.CommitAsync();
                return Ok(new { message = "User deleted." });
            }
            catch (DbUpdateException dbEx)
            {
                await tx.RollbackAsync();
                var inner = dbEx.InnerException?.Message ?? dbEx.Message;
                return BadRequest(new { message = "Failed to delete user due to dependent data.", detail = inner });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, new { message = "An error occurred while deleting user.", detail = ex.Message });
            }
        }

        [Authorize]
        [HttpPost("report")]
        [SwaggerOperation(Summary = "Report a user (authenticated users)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> CreateReport([FromBody] CreateReportRequest req)
        {
            await EnsureInitAsync();

            if (req == null || string.IsNullOrWhiteSpace(req.Reason))
                return BadRequest(new { message = "Invalid request." });

            int? reportedUserId = null;

            if (req.ReportedUserId.HasValue && req.ReportedUserId.Value > 0)
            {
                reportedUserId = req.ReportedUserId.Value;
            }
            else if (!string.IsNullOrWhiteSpace(req.ReportedUsername))
            {
                var ru = await _context.Users.FirstOrDefaultAsync(u => u.Username == req.ReportedUsername);
                if (ru != null) reportedUserId = ru.UserId;
            }
            else if (req.ReportedPostId.HasValue && req.ReportedPostId.Value > 0)
            {
                var post = await _context.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.PostId == req.ReportedPostId.Value);
                if (post != null) reportedUserId = post.UserId;
            }

            if (!reportedUserId.HasValue)
                return NotFound(new { message = "Reported user not found." });

            var reporterUsername = User.Identity?.Name;
            var reporter = await _context.Users.FirstOrDefaultAsync(u => u.Username == reporterUsername);
            if (reporter == null) return Unauthorized(new { message = "Reporting user not found." });

            var report = new Report
            {
                ReportedUserId = reportedUserId.Value,
                ReportingUserId = reporter.UserId,
                Reason = req.Reason,
                CreatedAt = DateTime.UtcNow
            };

            _context.Reports.Add(report);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetReportById), new { id = report.ReportId }, new { reportId = report.ReportId });
        }

        [Authorize(Roles = "admin")]
        [HttpGet("report")]
        [SwaggerOperation(Summary = "Get all reports (Admin only)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> GetAllReports()
        {
            await EnsureInitAsync();

            var reports = await _context.Reports
                .Include(r => r.ReportingUser)
                .Include(r => r.ReportedUser)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new ReportResponseDto
                {
                    ReportId = r.ReportId,
                    ReportedUserId = r.ReportedUserId,
                    ReportedUsername = r.ReportedUser != null ? r.ReportedUser.Username : null,
                    ReportingUserId = r.ReportingUserId,
                    ReporterUsername = r.ReportingUser != null ? r.ReportingUser.Username : null,
                    Reason = r.Reason,
                    CreatedAt = r.CreatedAt
                })
                .ToListAsync();

            return Ok(reports);
        }

        [Authorize(Roles = "admin")]
        [HttpGet("report/{id:int}")]
        [SwaggerOperation(Summary = "Get report by id (Admin only)", Tags = new[] { "User Management" })]
        public async Task<IActionResult> GetReportById(int id)
        {
            await EnsureInitAsync();

            var r = await _context.Reports
                .Include(rep => rep.ReportingUser)
                .Include(rep => rep.ReportedUser)
                .FirstOrDefaultAsync(rep => rep.ReportId == id);

            if (r == null) return NotFound();

            var dto = new ReportResponseDto
            {
                ReportId = r.ReportId,
                ReportedUserId = r.ReportedUserId,
                ReportedUsername = r.ReportedUser?.Username,
                ReportingUserId = r.ReportingUserId,
                ReporterUsername = r.ReportingUser?.Username,
                Reason = r.Reason,
                CreatedAt = r.CreatedAt
            };

            return Ok(dto);
        }

        private string? BuildAbsoluteUrl(string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            if (relativePath.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return relativePath;
            var req = HttpContext?.Request;
            if (req == null) return relativePath;
            var baseUrl = $"{req.Scheme}://{req.Host}";
            if (!relativePath.StartsWith("/")) relativePath = "/" + relativePath;
            return baseUrl + relativePath;
        }

        private async Task<string?> SaveProfileImageAsync(IFormFile file)
        {
            await EnsureInitAsync();

            if (file == null || file.Length == 0) return null;
            if (file.Length > _maxFileSizeBytes) return null;

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!_allowedExtensions.Contains(ext)) return null;

            var uploadsDir = Path.Combine(_env.ContentRootPath, "wwwroot", _uploadsRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(uploadsDir)) Directory.CreateDirectory(uploadsDir);

            var fileName = $"{Guid.NewGuid():N}{ext}";
            var savePath = Path.Combine(uploadsDir, fileName);

            using var stream = System.IO.File.Create(savePath);
            await file.CopyToAsync(stream);

            return $"/{_uploadsRelativePath.TrimEnd('/')}/{fileName}";
        }

        private void TryDeletePhysicalFile(string? relativePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(relativePath)) return;
                var p = relativePath.TrimStart('/');
                var physical = Path.Combine(_env.ContentRootPath, "wwwroot", p.Replace('/', Path.DirectorySeparatorChar));
                if (System.IO.File.Exists(physical)) System.IO.File.Delete(physical);
            }
            catch
            {
            }
        }

        private string CreateToken(User user, out int expiresIn)
        {
            var normalizedRole = NormalizeRole(user.Role);
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, normalizedRole),
                new Claim("role", normalizedRole)
            };

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"] ?? ""));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var expireMinutesStr = _configuration["Jwt:ExpireMinutes"] ?? "60";
            if (!double.TryParse(expireMinutesStr, out double expireMinutes)) expireMinutes = 60;
            var expires = DateTime.UtcNow.AddMinutes(expireMinutes);

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"],
                audience: _configuration["Jwt:Audience"],
                claims: claims,
                expires: expires,
                signingCredentials: creds
            );

            expiresIn = (int)TimeSpan.FromMinutes(expireMinutes).TotalSeconds;
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
