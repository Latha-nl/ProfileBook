using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProfileBook.API.Data;
using ProfileBook.API.Models;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Swashbuckle.AspNetCore.Annotations;

namespace ProfileBook.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class GroupController : ControllerBase
    {
        private readonly AppDbContext _context;

        public GroupController(AppDbContext context)
        {
            _context = context;
        }

        public class CreateGroupRequest
        {
            [Required]
            [MaxLength(100)]
            public string Name { get; set; }

            [MaxLength(500)]
            public string? Description { get; set; }

            public List<string>? MemberUsernames { get; set; }
        }

        public class UpdateGroupRequest
        {
            [Required]
            [MaxLength(100)]
            public string Name { get; set; }

            [MaxLength(500)]
            public string? Description { get; set; }

            public List<string>? MemberUsernames { get; set; }
        }

        public class MemberResponse
        {
            public int UserId { get; set; }
            public string Username { get; set; } = null!;
        }

        public class GroupResponse
        {
            public int GroupId { get; set; }
            public string Name { get; set; } = null!;
            public string? Description { get; set; }
            public string Owner { get; set; } = null!;
            public DateTime CreatedAt { get; set; }
            public List<MemberResponse> Members { get; set; } = new List<MemberResponse>();
        }

        private static string NormalizeRole(string? incoming)
        {
            if (string.IsNullOrWhiteSpace(incoming)) return "user";
            var r = incoming.Trim().ToLowerInvariant();
            return r == "admin" ? "admin" : "user";
        }

        private string GetNormalizedRoleFromClaims()
        {
            var roleClaim = User.Claims.FirstOrDefault(c =>
                string.Equals(c.Type, ClaimTypes.Role, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase)
            )?.Value;

            return NormalizeRole(roleClaim);
        }

        private async Task<User?> GetCurrentUserAsync()
        {
            var username = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
        }

        private static List<string> NormalizeUsernamesList(IEnumerable<string>? list)
        {
            if (list == null) return new List<string>();
            return list
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(s => s.ToLowerInvariant())
                .ToList();
        }

        [Authorize]
        [HttpPost]
        [SwaggerOperation(Summary = "Create a new group (owner = logged-in user). Optionally provide MemberUsernames to add members at creation).")]
        public async Task<IActionResult> CreateGroup([FromBody] CreateGroupRequest request)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var user = await GetCurrentUserAsync();
            if (user == null) return Unauthorized("User not found.");

            var group = new Group
            {
                Name = request.Name,
                Description = request.Description,
                OwnerId = user.UserId
            };

            _context.Groups.Add(group);
            await _context.SaveChangesAsync();

            if (request.MemberUsernames != null && request.MemberUsernames.Any())
            {
                var normalized = NormalizeUsernamesList(request.MemberUsernames)
                    .Where(u => !string.Equals(u, user.Username?.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (normalized.Any())
                {
                    var desiredUsers = await _context.Users
                        .Where(u => normalized.Contains(u.Username.ToLower()))
                        .ToListAsync();

                    foreach (var m in desiredUsers)
                    {
                        var exists = await _context.GroupMembers.AnyAsync(gm => gm.GroupId == group.GroupId && gm.UserId == m.UserId);
                        if (!exists)
                        {
                            var gm = new GroupMember
                            {
                                GroupId = group.GroupId,
                                UserId = m.UserId,
                                User = m,
                                Group = group
                            };
                            _context.GroupMembers.Add(gm);
                        }
                    }

                    await _context.SaveChangesAsync();
                }
            }

            var created = await _context.Groups
                .Include(g => g.Owner)
                .Include(g => g.Members).ThenInclude(m => m.User)
                .FirstOrDefaultAsync(g => g.GroupId == group.GroupId);

            var response = new GroupResponse
            {
                GroupId = created!.GroupId,
                Name = created.Name,
                Description = created.Description,
                Owner = created.Owner?.Username ?? string.Empty,
                CreatedAt = created.CreatedAt,
                Members = created.Members.Select(m => new MemberResponse
                {
                    UserId = m.UserId,
                    Username = m.User?.Username ?? string.Empty
                }).ToList()
            };

            return Ok(new { message = "Group created successfully", group = response });
        }

        [HttpGet]
        [SwaggerOperation(Summary = "Get all groups (public). Returns members list.")]
        public async Task<IActionResult> GetAllGroups()
        {
            var groups = await _context.Groups
                .Include(g => g.Owner)
                .Include(g => g.Members).ThenInclude(m => m.User)
                .OrderByDescending(g => g.CreatedAt)
                .ToListAsync();

            var res = groups.Select(g => new GroupResponse
            {
                GroupId = g.GroupId,
                Name = g.Name,
                Description = g.Description,
                Owner = g.Owner?.Username ?? string.Empty,
                CreatedAt = g.CreatedAt,
                Members = g.Members.Select(m => new MemberResponse
                {
                    UserId = m.UserId,
                    Username = m.User?.Username ?? string.Empty
                }).ToList()
            }).ToList();

            return Ok(res);
        }

        [Authorize]
        [HttpGet("my")]
        [SwaggerOperation(Summary = "Get groups created by the logged-in user (owner). If the caller is admin, returns all groups.")]
        public async Task<IActionResult> GetMyGroups()
        {
            var user = await GetCurrentUserAsync();
            if (user == null) return Unauthorized("User not found.");

            var normalizedRole = GetNormalizedRoleFromClaims();
            if (normalizedRole == "admin")
            {
                var groups = await _context.Groups
                    .Include(g => g.Owner)
                    .Include(g => g.Members).ThenInclude(m => m.User)
                    .OrderByDescending(g => g.CreatedAt)
                    .ToListAsync();

                var resAll = groups.Select(g => new GroupResponse
                {
                    GroupId = g.GroupId,
                    Name = g.Name,
                    Description = g.Description,
                    Owner = g.Owner?.Username ?? string.Empty,
                    CreatedAt = g.CreatedAt,
                    Members = g.Members.Select(m => new MemberResponse
                    {
                        UserId = m.UserId,
                        Username = m.User?.Username ?? string.Empty
                    }).ToList()
                }).ToList();

                return Ok(resAll);
            }

            var groupsOwner = await _context.Groups
                .Where(g => g.OwnerId == user.UserId)
                .Include(g => g.Members).ThenInclude(m => m.User)
                .OrderByDescending(g => g.CreatedAt)
                .ToListAsync();

            var resOwner = groupsOwner.Select(g => new GroupResponse
            {
                GroupId = g.GroupId,
                Name = g.Name,
                Description = g.Description,
                Owner = user.Username,
                CreatedAt = g.CreatedAt,
                Members = g.Members.Select(m => new MemberResponse
                {
                    UserId = m.UserId,
                    Username = m.User?.Username ?? string.Empty
                }).ToList()
            }).ToList();

            return Ok(resOwner);
        }

        [Authorize]
        [HttpPut("{id}")]
        [SwaggerOperation(Summary = "Update a group (only owner or admin can update). Optionally replace members by providing MemberUsernames.")]
        public async Task<IActionResult> UpdateGroup(int id, [FromBody] UpdateGroupRequest request)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var username = User.Identity?.Name;
            var normalizedRole = GetNormalizedRoleFromClaims();

            var group = await _context.Groups
                .Include(g => g.Owner)
                .Include(g => g.Members).ThenInclude(m => m.User)
                .FirstOrDefaultAsync(g => g.GroupId == id);

            if (group == null) return NotFound("Group not found.");

            if (group.Owner?.Username != username && normalizedRole != "admin")
                return Forbid("You cannot edit this group.");

            group.Name = request.Name;
            group.Description = request.Description;

            if (request.MemberUsernames != null)
            {
                var desiredNormalized = NormalizeUsernamesList(request.MemberUsernames)
                    .Where(u => !string.Equals(u, group.Owner?.Username?.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var desiredUsers = new List<User>();
                if (desiredNormalized.Any())
                {
                    desiredUsers = await _context.Users
                        .Where(u => desiredNormalized.Contains(u.Username.ToLower()))
                        .ToListAsync();
                }

                var desiredUserIds = new HashSet<int>(desiredUsers.Select(u => u.UserId));
                var existingMembers = group.Members.ToList();
                var existingMemberIds = existingMembers.Select(m => m.UserId).ToList();

                var toRemove = existingMembers.Where(m => !desiredUserIds.Contains(m.UserId)).ToList();
                if (toRemove.Any())
                {
                    _context.GroupMembers.RemoveRange(toRemove);
                }

                var existingIdsSet = new HashSet<int>(existingMemberIds);
                foreach (var u in desiredUsers)
                {
                    if (!existingIdsSet.Contains(u.UserId))
                    {
                        var gm = new GroupMember
                        {
                            GroupId = group.GroupId,
                            UserId = u.UserId,
                            User = u,
                            Group = group
                        };
                        _context.GroupMembers.Add(gm);
                    }
                }
            }

            await _context.SaveChangesAsync();

            var updated = await _context.Groups
                .Include(g => g.Owner)
                .Include(g => g.Members).ThenInclude(m => m.User)
                .FirstOrDefaultAsync(g => g.GroupId == id);

            var resp = new GroupResponse
            {
                GroupId = updated!.GroupId,
                Name = updated.Name,
                Description = updated.Description,
                Owner = updated.Owner?.Username ?? string.Empty,
                CreatedAt = updated.CreatedAt,
                Members = updated.Members.Select(m => new MemberResponse
                {
                    UserId = m.UserId,
                    Username = m.User?.Username ?? string.Empty
                }).ToList()
            };

            return Ok(new { message = "Group updated successfully", group = resp });
        }

        [Authorize]
        [HttpDelete("{id}")]
        [SwaggerOperation(Summary = "Delete a group (only owner or admin can delete).")]
        public async Task<IActionResult> DeleteGroup(int id)
        {
            var username = User.Identity?.Name;
            var normalizedRole = GetNormalizedRoleFromClaims();

            var group = await _context.Groups.Include(g => g.Owner).Include(g => g.Members).FirstOrDefaultAsync(g => g.GroupId == id);
            if (group == null) return NotFound("Group not found.");

            if (group.Owner?.Username != username && normalizedRole != "admin")
                return Forbid("You cannot delete this group.");

            if (group.Members != null && group.Members.Any())
            {
                _context.GroupMembers.RemoveRange(group.Members);
            }

            _context.Groups.Remove(group);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Group deleted successfully" });
        }
    }
}
