namespace ProfileBook.API.Models
{
    public class User
    {
        public int UserId { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }   // TODO: hash in Sprint 3
        public string Role { get; set; }  // "User" / "Admin"
        public string? ProfileImage { get; set; } // stored as relative path: /uploads/profiles/<file>
        public string? Email { get; set; }     // Optional email
    }
}
