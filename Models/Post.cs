using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ProfileBook.API.Models
{
    public class Post
    {
        [Key]
        public int PostId { get; set; }

        // Foreign key – filled automatically in controller from token
        public int UserId { get; set; }

        [ForeignKey("UserId")]
        public User User { get; set; }   // Navigation property

        [Required]
        [MaxLength(500)]
        public string Content { get; set; }

        public string? PostImage { get; set; }

        public string Status { get; set; } = "Pending"; // Pending / Approved / Rejected

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // NEW: navigation collections for comments and likes
        public ICollection<Comment> Comments { get; set; } = new List<Comment>();
        public ICollection<PostLike> Likes { get; set; } = new List<PostLike>();
    }

    // Comment entity (stored in same file to avoid adding new file)
    public class Comment
    {
        [Key]
        public int CommentId { get; set; }

        [Required]
        public int PostId { get; set; }
        [ForeignKey("PostId")]
        public Post Post { get; set; }

        [Required]
        public int UserId { get; set; }
        [ForeignKey("UserId")]
        public User User { get; set; }

        [Required]
        [MaxLength(1000)]
        public string Content { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // PostLike entity (stored in same file to avoid adding new file)
    public class PostLike
    {
        [Key]
        public int PostLikeId { get; set; }

        [Required]
        public int PostId { get; set; }
        [ForeignKey("PostId")]
        public Post Post { get; set; }

        [Required]
        public int UserId { get; set; }
        [ForeignKey("UserId")]
        public User User { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
