using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProfileBook.API.Data;
using ProfileBook.API.Models;
using Swashbuckle.AspNetCore.Annotations;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace ProfileBook.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PostController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;

        public PostController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        public class CreatePostForm
        {
            [MaxLength(500)]
            public string Content { get; set; } = string.Empty;
            public IFormFile? Image { get; set; }
            public string? PostImageUrl { get; set; }
        }

        public class UpdatePostRequest
        {
            [Required]
            [MaxLength(500)]
            public string Content { get; set; } = string.Empty;
            public string? PostImage { get; set; }
            [Required]
            public string Status { get; set; } = "pending";
        }

        public class PostResponse
        {
            public int PostId { get; set; }
            public string Content { get; set; } = string.Empty;
            public string? PostImageUrl { get; set; }
            public string? ProfileImageUrl { get; set; }
            public string Status { get; set; } = "Pending";
            public DateTime CreatedAt { get; set; }
            public string Username { get; set; } = string.Empty;
            public int LikeCount { get; set; }
            public List<CommentResponse> Comments { get; set; } = new List<CommentResponse>();
        }

        public class CommentResponse
        {
            public int CommentId { get; set; }
            public string Username { get; set; } = string.Empty;
            public string Content { get; set; } = string.Empty;
            public DateTime CreatedAt { get; set; }
        }

        public class CreateCommentRequest
        {
            [Required]
            [MaxLength(1000)]
            public string Content { get; set; } = string.Empty;
        }

        private static string NormalizeRole(string? incoming)
        {
            if (string.IsNullOrWhiteSpace(incoming)) return "user";
            var r = incoming.Trim().ToLowerInvariant();
            return r == "admin" ? "admin" : "user";
        }

        private string GetNormalizedRole()
        {
            var roleClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role || c.Type == "role")?.Value;
            return NormalizeRole(roleClaim);
        }

        private string? BuildAbsoluteUrl(string? relativeOrAbsolute)
        {
            if (string.IsNullOrWhiteSpace(relativeOrAbsolute)) return null;
            if (relativeOrAbsolute.StartsWith("http", System.StringComparison.OrdinalIgnoreCase))
                return relativeOrAbsolute;
            var req = HttpContext?.Request;
            if (req == null) return relativeOrAbsolute;
            var baseUrl = $"{req.Scheme}://{req.Host}";
            if (!relativeOrAbsolute.StartsWith("/")) relativeOrAbsolute = "/" + relativeOrAbsolute;
            return baseUrl + relativeOrAbsolute;
        }

        private async Task<string?> SavePostImageAsync(IFormFile file)
        {
            if (file == null || file.Length == 0) return null;
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var allowed = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            if (!allowed.Contains(ext)) return null;
            var uploadsDir = Path.Combine(_env.ContentRootPath, "wwwroot", "uploads", "posts");
            if (!Directory.Exists(uploadsDir)) Directory.CreateDirectory(uploadsDir);
            var fileName = $"{Guid.NewGuid():N}{ext}";
            var savePath = Path.Combine(uploadsDir, fileName);
            using var stream = System.IO.File.Create(savePath);
            await file.CopyToAsync(stream);
            return $"/uploads/posts/{fileName}";
        }

        private async Task<User?> GetCurrentUserAsync()
        {
            var username = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
        }

        [Authorize]
        [HttpPost]
        [Consumes("multipart/form-data")]
        [SwaggerOperation(Summary = "Create a new post (file upload or external image)")]
        public async Task<IActionResult> CreatePost([FromForm] CreatePostForm request)
        {
            var username = User.Identity?.Name;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null) return Unauthorized();

            string? imageUrl = null;
            if (request.Image != null && request.Image.Length > 0)
            {
                imageUrl = await SavePostImageAsync(request.Image);
            }
            else if (!string.IsNullOrWhiteSpace(request.PostImageUrl))
            {
                imageUrl = request.PostImageUrl!.Trim();
            }

            var post = new Post
            {
                UserId = user.UserId,
                Content = (request.Content ?? string.Empty).Trim(),
                PostImage = imageUrl,
                Status = "pending",
                CreatedAt = DateTime.UtcNow
            };

            _context.Posts.Add(post);
            await _context.SaveChangesAsync();

            var response = new PostResponse
            {
                PostId = post.PostId,
                Content = post.Content,
                PostImageUrl = BuildAbsoluteUrl(post.PostImage),
                ProfileImageUrl = BuildAbsoluteUrl(user.ProfileImage),
                Status = post.Status,
                CreatedAt = post.CreatedAt,
                Username = user.Username,
                LikeCount = 0,
                Comments = new List<CommentResponse>()
            };

            return Ok(new { message = "Post created successfully", post = response });
        }

        [Authorize]
        [HttpPut("{id}")]
        [SwaggerOperation(Summary = "Update a post (owner or admin)")]
        public async Task<IActionResult> UpdatePost(int id, [FromBody] UpdatePostRequest request)
        {
            var username = User.Identity?.Name;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null) return Unauthorized();

            var post = await _context.Posts.FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            var role = GetNormalizedRole();
            if (post.UserId != user.UserId && role != "admin")
                return Forbid();

            post.Content = request.Content;
            post.PostImage = request.PostImage;
            if (role == "admin") post.Status = request.Status;

            await _context.SaveChangesAsync();
            return Ok(new { message = "Post updated successfully" });
        }

        [HttpGet]
        [SwaggerOperation(Summary = "Get all posts (public feed)")]
        public async Task<IActionResult> GetPosts()
        {
            var posts = await _context.Posts
                .Include(p => p.User)
                .Include(p => p.Comments).ThenInclude(c => c.User)
                .Include(p => p.Likes)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            var response = posts.Select(p => new PostResponse
            {
                PostId = p.PostId,
                Content = p.Content,
                PostImageUrl = BuildAbsoluteUrl(p.PostImage),
                ProfileImageUrl = BuildAbsoluteUrl(p.User?.ProfileImage),
                Status = p.Status,
                CreatedAt = p.CreatedAt,
                Username = p.User?.Username ?? string.Empty,
                LikeCount = p.Likes?.Count ?? 0,
                Comments = p.Comments?.OrderBy(c => c.CreatedAt).Select(c => new CommentResponse
                {
                    CommentId = c.CommentId,
                    Username = c.User?.Username ?? string.Empty,
                    Content = c.Content,
                    CreatedAt = c.CreatedAt
                }).ToList() ?? new List<CommentResponse>()
            });

            return Ok(response);
        }

        [HttpGet("{id}")]
        [SwaggerOperation(Summary = "Get single post by id")]
        public async Task<IActionResult> GetPostById(int id)
        {
            var p = await _context.Posts
                .Include(pp => pp.User)
                .Include(pp => pp.Comments).ThenInclude(c => c.User)
                .Include(pp => pp.Likes)
                .FirstOrDefaultAsync(pp => pp.PostId == id);

            if (p == null) return NotFound();

            var resp = new PostResponse
            {
                PostId = p.PostId,
                Content = p.Content,
                PostImageUrl = BuildAbsoluteUrl(p.PostImage),
                ProfileImageUrl = BuildAbsoluteUrl(p.User?.ProfileImage),
                Status = p.Status,
                CreatedAt = p.CreatedAt,
                Username = p.User?.Username ?? string.Empty,
                LikeCount = p.Likes?.Count ?? 0,
                Comments = p.Comments?.OrderBy(c => c.CreatedAt).Select(c => new CommentResponse
                {
                    CommentId = c.CommentId,
                    Username = c.User?.Username ?? string.Empty,
                    Content = c.Content,
                    CreatedAt = c.CreatedAt
                }).ToList() ?? new List<CommentResponse>()
            };

            return Ok(resp);
        }

        [Authorize]
        [HttpGet("my")]
        [SwaggerOperation(Summary = "Get posts created by logged-in user")]
        public async Task<IActionResult> GetMyPosts()
        {
            var user = await GetCurrentUserAsync();
            if (user == null) return Unauthorized();

            var posts = await _context.Posts
                .Where(p => p.UserId == user.UserId)
                .Include(p => p.Comments).ThenInclude(c => c.User)
                .Include(p => p.Likes)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            var response = posts.Select(p => new PostResponse
            {
                PostId = p.PostId,
                Content = p.Content,
                PostImageUrl = BuildAbsoluteUrl(p.PostImage),
                ProfileImageUrl = BuildAbsoluteUrl(user.ProfileImage),
                Status = p.Status,
                CreatedAt = p.CreatedAt,
                Username = user.Username,
                LikeCount = p.Likes?.Count ?? 0,
                Comments = p.Comments?.OrderBy(c => c.CreatedAt).Select(c => new CommentResponse
                {
                    CommentId = c.CommentId,
                    Username = c.User?.Username ?? string.Empty,
                    Content = c.Content,
                    CreatedAt = c.CreatedAt
                }).ToList() ?? new List<CommentResponse>()
            });

            return Ok(response);
        }

        [Authorize]
        [HttpDelete("{id}")]
        [SwaggerOperation(Summary = "Delete a post (owner or admin)")]
        public async Task<IActionResult> DeletePost(int id)
        {
            var username = User.Identity?.Name;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null) return Unauthorized();

            var post = await _context.Posts.FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            var role = GetNormalizedRole();
            if (post.UserId != user.UserId && role != "admin")
                return Forbid();

            _context.Posts.Remove(post);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Post deleted successfully" });
        }

        [Authorize(Roles = "admin")]
        [HttpPut("{id}/approve")]
        [SwaggerOperation(Summary = "Approve a post (Admin only)")]
        public async Task<IActionResult> ApprovePost(int id)
        {
            var post = await _context.Posts.FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            post.Status = "approved";
            await _context.SaveChangesAsync();

            return Ok(new { message = "Post approved successfully" });
        }

        [Authorize(Roles = "admin")]
        [HttpDelete("{id}/reject")]
        [SwaggerOperation(Summary = "Reject (delete) a post (Admin only)")]
        public async Task<IActionResult> RejectPost(int id)
        {
            var post = await _context.Posts.FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            _context.Posts.Remove(post);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Post rejected and deleted." });
        }

        [Authorize]
        [HttpPost("{id}/like")]
        [SwaggerOperation(Summary = "Like a post (authorized users). Idempotent per user.")]
        public async Task<IActionResult> LikePost(int id)
        {
            var user = await GetCurrentUserAsync();
            if (user == null) return Unauthorized();

            var post = await _context.Posts.Include(p => p.Likes).FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            var already = await _context.PostLikes.AnyAsync(l => l.PostId == id && l.UserId == user.UserId);
            if (!already)
            {
                var like = new PostLike
                {
                    PostId = id,
                    UserId = user.UserId,
                    CreatedAt = DateTime.UtcNow
                };
                _context.PostLikes.Add(like);
                await _context.SaveChangesAsync();
            }

            var likeCount = await _context.PostLikes.CountAsync(l => l.PostId == id);
            return Ok(new { likeCount });
        }

        [Authorize]
        [HttpPost("{id}/comment")]
        [SwaggerOperation(Summary = "Add a comment to a post (authorized users).")]
        public async Task<IActionResult> AddComment(int id, [FromBody] CreateCommentRequest request)
        {
            var user = await GetCurrentUserAsync();
            if (user == null) return Unauthorized();

            var post = await _context.Posts.FirstOrDefaultAsync(p => p.PostId == id);
            if (post == null) return NotFound();

            var comment = new Comment
            {
                PostId = id,
                UserId = user.UserId,
                Content = (request.Content ?? string.Empty).Trim(),
                CreatedAt = DateTime.UtcNow
            };

            _context.Comments.Add(comment);
            await _context.SaveChangesAsync();

            var resp = new CommentResponse
            {
                CommentId = comment.CommentId,
                Username = user.Username,
                Content = comment.Content,
                CreatedAt = comment.CreatedAt
            };

            return Ok(new { comment = resp });
        }
    }
}