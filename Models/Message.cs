// Models/Message.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ProfileBook.API.Models
{
    public class Message
    {
        [Key]
        public int MessageId { get; set; }

        [Required]
        public int SenderId { get; set; }

        [ForeignKey("SenderId")]
        public User Sender { get; set; } = null!;

        public int? ReceiverId { get; set; } // For direct messages
        [ForeignKey("ReceiverId")]
        public User? Receiver { get; set; }

        public int? GroupId { get; set; } // For group messages (optional)
        [ForeignKey("GroupId")]
        public Group? Group { get; set; }

        // Use exact requested column name
        [Required]
        [MaxLength(1000)]
        [Column("MessageContent")]
        public string MessageContent { get; set; } = string.Empty;

        // Use exact requested column name
        [Column("TimeStamp")]
        public DateTime TimeStamp { get; set; } = DateTime.UtcNow;
    }
}
