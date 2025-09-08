// Controllers/MessageController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProfileBook.API.Data;
using ProfileBook.API.Models;
using Swashbuckle.AspNetCore.Annotations;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System;

namespace ProfileBook.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MessageController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;

        public MessageController(AppDbContext context, IWebHostEnvironment env)
        {
            _context = context;
            _env = env;
        }

        // Request DTO (create message)
        public class SendMessageRequest
        {
            [Required]
            public string MessageContent { get; set; } = string.Empty;

            /// <summary>Optional: receiver username for direct message</summary>
            public string? ReceiverUsername { get; set; }

            /// <summary>Optional: group id for group message</summary>
            public int? GroupId { get; set; }
        }

        // Response DTO (returns messages)
        public class MessageResponse
        {
            public int MessageId { get; set; }
            public string Sender { get; set; } = string.Empty;
            public string? SenderProfileImageUrl { get; set; }
            public string? Receiver { get; set; }
            public string? ReceiverProfileImageUrl { get; set; }
            public int? GroupId { get; set; }
            public string MessageContent { get; set; } = string.Empty;
            public DateTime TimeStamp { get; set; }
        }

        // Helper: build absolute url for images (if you use profile images)
        private static string? BuildAbsoluteUrl(HttpRequest? request, string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            if (relativePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return relativePath;
            }

            if (request == null) return relativePath;

            var baseUrl = $"{request.Scheme}://{request.Host}";
            if (!relativePath.StartsWith("/")) relativePath = "/" + relativePath;
            return baseUrl + relativePath;
        }

        // POST /api/Message
        [Authorize]
        [HttpPost]
        [SwaggerOperation(Summary = "Send a message to another user (direct) or to a group")]
        public async Task<IActionResult> SendMessage([FromBody] SendMessageRequest request)
        {
            if (request == null) return BadRequest("Invalid request.");
            if (string.IsNullOrWhiteSpace(request.MessageContent)) return BadRequest("MessageContent cannot be empty.");

            var senderUsername = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(senderUsername)) return Unauthorized("Sender identity not found.");

            // Use client-side comparison to avoid EF translation issues
            var sender = _context.Users.AsEnumerable()
                .FirstOrDefault(u => string.Equals(u.Username, senderUsername, StringComparison.OrdinalIgnoreCase));
            if (sender == null) return Unauthorized("Sender not found.");

            int? receiverId = null;
            if (!string.IsNullOrWhiteSpace(request.ReceiverUsername))
            {
                var receiverUser = _context.Users.AsEnumerable()
                    .FirstOrDefault(u => string.Equals(u.Username, request.ReceiverUsername, StringComparison.OrdinalIgnoreCase));
                if (receiverUser == null) return NotFound("Receiver not found.");
                receiverId = receiverUser.UserId;
            }

            if (request.GroupId.HasValue)
            {
                var groupExists = await _context.Groups.AnyAsync(g => g.GroupId == request.GroupId.Value);
                if (!groupExists) return NotFound("Group not found.");
            }

            var msg = new Message
            {
                SenderId = sender.UserId,
                ReceiverId = receiverId,
                GroupId = request.GroupId,
                MessageContent = request.MessageContent.Trim(),
                TimeStamp = DateTime.UtcNow
            };

            _context.Messages.Add(msg);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Message sent successfully", messageId = msg.MessageId });
        }

        // GET /api/Message/user/{username}  - get all direct messages with this user
        [Authorize]
        [HttpGet("user/{username}")]
        [SwaggerOperation(Summary = "Get all direct messages with a specific user")]
        public async Task<IActionResult> GetMessagesWithUser(string username)
        {
            if (string.IsNullOrWhiteSpace(username)) return BadRequest("Username is required.");

            var currentUsernameClaim = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(currentUsernameClaim)) return Unauthorized("Current user identity not found.");

            var currentUser = _context.Users.AsEnumerable()
                .FirstOrDefault(u => string.Equals(u.Username, currentUsernameClaim, StringComparison.OrdinalIgnoreCase));
            var otherUser = _context.Users.AsEnumerable()
                .FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));

            if (currentUser == null) return NotFound("Current user not found.");
            if (otherUser == null) return NotFound("Other user not found.");

            // 1) Select only DB fields (no controller method calls). Materialize to memory.
            var rawMessages = await _context.Messages
                .Where(m =>
                    (m.SenderId == currentUser.UserId && m.ReceiverId == otherUser.UserId) ||
                    (m.SenderId == otherUser.UserId && m.ReceiverId == currentUser.UserId))
                .Include(m => m.Sender)
                .Include(m => m.Receiver)
                .OrderBy(m => m.TimeStamp)
                .Select(m => new
                {
                    m.MessageId,
                    SenderUsername = m.Sender != null ? m.Sender.Username : null,
                    SenderProfileImage = m.Sender != null ? m.Sender.ProfileImage : null,
                    ReceiverUsername = m.Receiver != null ? m.Receiver.Username : null,
                    ReceiverProfileImage = m.Receiver != null ? m.Receiver.ProfileImage : null,
                    m.GroupId,
                    m.MessageContent,
                    m.TimeStamp
                })
                .ToListAsync();

            var requestObj = HttpContext?.Request;
            var responses = rawMessages.Select(m => new MessageResponse
            {
                MessageId = m.MessageId,
                Sender = m.SenderUsername ?? string.Empty,
                SenderProfileImageUrl = !string.IsNullOrWhiteSpace(m.SenderProfileImage) ? BuildAbsoluteUrl(requestObj, m.SenderProfileImage) : null,
                Receiver = m.ReceiverUsername,
                ReceiverProfileImageUrl = !string.IsNullOrWhiteSpace(m.ReceiverProfileImage) ? BuildAbsoluteUrl(requestObj, m.ReceiverProfileImage) : null,
                GroupId = m.GroupId,
                MessageContent = m.MessageContent,
                TimeStamp = m.TimeStamp
            }).ToList();

            return Ok(responses);
        }

        // NEW: GET /api/Message/inbox - get messages received by the current user
        // This returns messages where ReceiverId == currentUser.UserId (messages the user has received).
        [Authorize]
        [HttpGet("inbox")]
        [SwaggerOperation(Summary = "Get all messages received by the current user (inbox)")]
        public async Task<IActionResult> GetInboxMessages()
        {
            var currentUsernameClaim = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(currentUsernameClaim)) return Unauthorized("Current user identity not found.");

            var currentUser = _context.Users.AsEnumerable()
                .FirstOrDefault(u => string.Equals(u.Username, currentUsernameClaim, StringComparison.OrdinalIgnoreCase));
            if (currentUser == null) return NotFound("Current user not found.");

            var rawMessages = await _context.Messages
                .Where(m => m.ReceiverId == currentUser.UserId)
                .Include(m => m.Sender)
                .Include(m => m.Receiver)
                .OrderByDescending(m => m.TimeStamp)
                .Select(m => new
                {
                    m.MessageId,
                    SenderUsername = m.Sender != null ? m.Sender.Username : null,
                    SenderProfileImage = m.Sender != null ? m.Sender.ProfileImage : null,
                    ReceiverUsername = m.Receiver != null ? m.Receiver.Username : null,
                    ReceiverProfileImage = m.Receiver != null ? m.Receiver.ProfileImage : null,
                    m.GroupId,
                    m.MessageContent,
                    m.TimeStamp
                })
                .ToListAsync();

            var requestObj = HttpContext?.Request;
            var responses = rawMessages.Select(m => new MessageResponse
            {
                MessageId = m.MessageId,
                Sender = m.SenderUsername ?? string.Empty,
                SenderProfileImageUrl = !string.IsNullOrWhiteSpace(m.SenderProfileImage) ? BuildAbsoluteUrl(requestObj, m.SenderProfileImage) : null,
                Receiver = m.ReceiverUsername,
                ReceiverProfileImageUrl = !string.IsNullOrWhiteSpace(m.ReceiverProfileImage) ? BuildAbsoluteUrl(requestObj, m.ReceiverProfileImage) : null,
                GroupId = m.GroupId,
                MessageContent = m.MessageContent,
                TimeStamp = m.TimeStamp
            }).ToList();

            return Ok(responses);
        }

        // GET /api/Message/group/{groupId} - get group messages
        [Authorize]
        [HttpGet("group/{groupId}")]
        [SwaggerOperation(Summary = "Get all messages from a group")]
        public async Task<IActionResult> GetGroupMessages(int groupId)
        {
            var groupExists = await _context.Groups.AnyAsync(g => g.GroupId == groupId);
            if (!groupExists) return NotFound("Group not found.");

            var rawMessages = await _context.Messages
                .Where(m => m.GroupId == groupId)
                .Include(m => m.Sender)
                .Include(m => m.Receiver)
                .OrderBy(m => m.TimeStamp)
                .Select(m => new
                {
                    m.MessageId,
                    SenderUsername = m.Sender != null ? m.Sender.Username : null,
                    SenderProfileImage = m.Sender != null ? m.Sender.ProfileImage : null,
                    ReceiverUsername = m.Receiver != null ? m.Receiver.Username : null,
                    ReceiverProfileImage = m.Receiver != null ? m.Receiver.ProfileImage : null,
                    m.GroupId,
                    m.MessageContent,
                    m.TimeStamp
                })
                .ToListAsync();

            var requestObj = HttpContext?.Request;
            var responses = rawMessages.Select(m => new MessageResponse
            {
                MessageId = m.MessageId,
                Sender = m.SenderUsername ?? string.Empty,
                SenderProfileImageUrl = !string.IsNullOrWhiteSpace(m.SenderProfileImage) ? BuildAbsoluteUrl(requestObj, m.SenderProfileImage) : null,
                Receiver = m.ReceiverUsername,
                ReceiverProfileImageUrl = !string.IsNullOrWhiteSpace(m.ReceiverProfileImage) ? BuildAbsoluteUrl(requestObj, m.ReceiverProfileImage) : null,
                GroupId = m.GroupId,
                MessageContent = m.MessageContent,
                TimeStamp = m.TimeStamp
            }).ToList();

            return Ok(responses);
        }
    }
}
