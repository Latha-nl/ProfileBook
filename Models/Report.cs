using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ProfileBook.API.Models
{
    public class Report
    {
        [Key]
        public int ReportId { get; set; }

        // The user that was reported (target)
        public int ReportedUserId { get; set; }

        // The user who reported (actor)
        public int ReportingUserId { get; set; }

        [Required]
        [MaxLength(1000)]
        public string Reason { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // The reported user entity
        public User? ReportedUser { get; set; }

        // The reporting user entity
        public User? ReportingUser { get; set; }

        [NotMapped]
        public int ReporterId
        {
            get => ReportingUserId;
            set => ReportingUserId = value;
        }

        [NotMapped]
        public User? Reporter
        {
            get => ReportingUser;
            set => ReportingUser = value;
        }
    }
}
