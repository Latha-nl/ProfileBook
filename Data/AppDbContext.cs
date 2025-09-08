// Data/AppDbContext.cs
using Microsoft.EntityFrameworkCore;
using ProfileBook.API.Models;

namespace ProfileBook.API.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        // DbSets
        public DbSet<User> Users { get; set; } = null!;
        public DbSet<Post> Posts { get; set; } = null!;
        public DbSet<Group> Groups { get; set; } = null!;
        public DbSet<GroupMember> GroupMembers { get; set; } = null!;
        public DbSet<Message> Messages { get; set; } = null!;
        public DbSet<Report> Reports { get; set; } = null!;
        public DbSet<Comment> Comments { get; set; } = null!;
        public DbSet<PostLike> PostLikes { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // -------------------------
            // Report entity configuration
            // -------------------------
            modelBuilder.Entity<Report>(entity =>
            {
                entity.HasKey(r => r.ReportId);

                entity.Property(r => r.Reason)
                      .IsRequired()
                      .HasMaxLength(1000);

                entity.Property(r => r.CreatedAt)
                      .HasDefaultValueSql("GETUTCDATE()");

                entity.HasOne(r => r.ReportedUser)
                      .WithMany()
                      .HasForeignKey(r => r.ReportedUserId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.ReportingUser)
                      .WithMany()
                      .HasForeignKey(r => r.ReportingUserId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(r => r.ReportedUserId);
                entity.HasIndex(r => r.CreatedAt);
            });

            // -------------------------
            // Post entity configuration
            // -------------------------
            modelBuilder.Entity<Post>(entity =>
            {
                entity.HasKey(p => p.PostId);

                entity.Property(p => p.Content)
                      .IsRequired()
                      .HasMaxLength(500);

                entity.Property(p => p.CreatedAt)
                      .HasDefaultValueSql("GETUTCDATE()");

                entity.HasOne(p => p.User)
                      .WithMany()
                      .HasForeignKey(p => p.UserId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(p => p.CreatedAt);
            });

            // -------------------------
            // Comment entity configuration
            // -------------------------
            modelBuilder.Entity<Comment>(entity =>
            {
                entity.HasKey(c => c.CommentId);

                entity.Property(c => c.Content)
                      .IsRequired()
                      .HasMaxLength(1000);

                entity.Property(c => c.CreatedAt)
                      .HasDefaultValueSql("GETUTCDATE()");

                entity.HasOne(c => c.Post)
                      .WithMany(p => p.Comments)
                      .HasForeignKey(c => c.PostId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(c => c.User)
                      .WithMany()
                      .HasForeignKey(c => c.UserId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(c => c.PostId);
                entity.HasIndex(c => c.UserId);
                entity.HasIndex(c => c.CreatedAt);
            });

            // -------------------------
            // PostLike entity configuration
            // -------------------------
            modelBuilder.Entity<PostLike>(entity =>
            {
                entity.HasKey(l => l.PostLikeId);

                entity.Property(l => l.CreatedAt)
                      .HasDefaultValueSql("GETUTCDATE()");

                entity.HasOne(l => l.Post)
                      .WithMany(p => p.Likes)
                      .HasForeignKey(l => l.PostId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(l => l.User)
                      .WithMany()
                      .HasForeignKey(l => l.UserId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(l => l.PostId);
                entity.HasIndex(l => l.UserId);

                // optional DB-level uniqueness to prevent duplicate likes:
                // entity.HasAlternateKey(l => new { l.PostId, l.UserId });
            });

            // -------------------------
            // Group entity configuration
            // -------------------------
            modelBuilder.Entity<Group>(entity =>
            {
                entity.HasKey(g => g.GroupId);

                entity.Property(g => g.Name)
                      .IsRequired()
                      .HasMaxLength(100);

                entity.Property(g => g.Description)
                      .HasMaxLength(500);

                entity.Property(g => g.CreatedAt)
                      .HasDefaultValueSql("GETUTCDATE()");

                entity.HasOne(g => g.Owner)
                      .WithMany()
                      .HasForeignKey(g => g.OwnerId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(g => g.CreatedAt);
            });

            // -------------------------
            // GroupMember entity configuration
            // -------------------------
            modelBuilder.Entity<GroupMember>(entity =>
            {
                entity.HasKey(gm => gm.GroupMemberId);

                entity.HasIndex(gm => new { gm.GroupId, gm.UserId }).IsUnique();

                entity.HasOne(gm => gm.Group)
                      .WithMany(g => g.Members)
                      .HasForeignKey(gm => gm.GroupId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(gm => gm.User)
                      .WithMany()
                      .HasForeignKey(gm => gm.UserId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(gm => gm.GroupId);
                entity.HasIndex(gm => gm.UserId);
            });

            // -------------------------
            // Message entity configuration
            // (mapped to properties: MessageContent, TimeStamp)
            // -------------------------
            modelBuilder.Entity<Message>(entity =>
            {
                entity.HasKey(m => m.MessageId);

                // Map the string content to MessageContent column/property
                entity.Property(m => m.MessageContent)
                      .IsRequired()
                      .HasMaxLength(1000)
                      .HasColumnName("MessageContent");

                // TimeStamp column with DB default
                entity.Property(m => m.TimeStamp)
                      .HasDefaultValueSql("GETUTCDATE()")
                      .HasColumnName("TimeStamp");

                // Sender (required)
                entity.HasOne(m => m.Sender)
                      .WithMany()
                      .HasForeignKey(m => m.SenderId)
                      .OnDelete(DeleteBehavior.Restrict);

                // Receiver (optional)
                entity.HasOne(m => m.Receiver)
                      .WithMany()
                      .HasForeignKey(m => m.ReceiverId)
                      .OnDelete(DeleteBehavior.Restrict);

                // Group (optional)
                entity.HasOne(m => m.Group)
                      .WithMany()
                      .HasForeignKey(m => m.GroupId)
                      .OnDelete(DeleteBehavior.Cascade);

                // Indexes for common lookups
                entity.HasIndex(m => m.SenderId);
                entity.HasIndex(m => m.ReceiverId);
                entity.HasIndex(m => m.GroupId);
                entity.HasIndex(m => m.TimeStamp);
            });
        }
    }
}
