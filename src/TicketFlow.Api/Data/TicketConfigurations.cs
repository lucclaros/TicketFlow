using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.Api.Data;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        // Seeded categories use the low ids; the sequence leaves room for them.
        builder.Property(c => c.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100);
        builder.Property(c => c.Name).HasMaxLength(Category.NameMaxLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_Categories_Name", "btrim(\"Name\") <> ''"));

        // The case-insensitive unique index on the name is an expression index, added in the migration.
        builder.HasData(
            new Category { Id = 1, Name = "Hardware" },
            new Category { Id = 2, Name = "Software" },
            new Category { Id = 3, Name = "Network" },
            new Category { Id = 4, Name = "Access and accounts" },
            new Category { Id = 5, Name = "Other" });
    }
}

internal sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Number).UseIdentityAlwaysColumn();
        builder.Property(t => t.Title).HasMaxLength(Ticket.TitleMaxLength);
        builder.Property(t => t.Description).HasMaxLength(Ticket.DescriptionMaxLength);

        // Mapped by Npgsql to the xmin system column: no column is created.
        builder.Property(t => t.Version).IsRowVersion();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Tickets_Title", "btrim(\"Title\") <> ''");
            t.HasCheckConstraint("CK_Tickets_Description", "btrim(\"Description\") <> ''");
            t.HasCheckConstraint("CK_Tickets_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Tickets_Priority", "\"Priority\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_Tickets_UpdatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");

            // Work in progress or waiting always has someone responsible; resolved work has a date.
            t.HasCheckConstraint("CK_Tickets_Assignee", "\"Status\" NOT IN (2, 3) OR \"AssigneeId\" IS NOT NULL");
            t.HasCheckConstraint("CK_Tickets_ResolvedAt", "\"Status\" <> 4 OR \"ResolvedAt\" IS NOT NULL");
        });

        builder.HasIndex(t => t.Number).IsUnique();

        // The list, most recently updated first: the whole queue, one requester's tickets, and the
        // Mine and Unassigned views. The last two also serve their foreign keys.
        builder.HasIndex(t => new { t.UpdatedAt, t.Id });
        builder.HasIndex(t => new { t.RequesterId, t.UpdatedAt, t.Id });
        builder.HasIndex(t => new { t.AssigneeId, t.UpdatedAt, t.Id });

        // The list sorted by creation date or by priority.
        builder.HasIndex(t => new { t.CreatedAt, t.Id });
        builder.HasIndex(t => new { t.Priority, t.Id });

        // Trigrams let a search for part of a title (ILIKE '%term%') use an index.
        builder.HasIndex(t => t.Title).HasMethod("gin").HasOperators("gin_trgm_ops");

        builder.HasOne(t => t.Category).WithMany()
            .HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(t => t.RequesterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TicketHistoryConfiguration : IEntityTypeConfiguration<TicketHistoryEntry>
{
    public void Configure(EntityTypeBuilder<TicketHistoryEntry> builder)
    {
        builder.ToTable("TicketHistory", t =>
            t.HasCheckConstraint("CK_TicketHistory_EventType", "\"EventType\" BETWEEN 1 AND 5"));

        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.OldValue).HasMaxLength(TicketHistoryEntry.ValueMaxLength);
        builder.Property(h => h.NewValue).HasMaxLength(TicketHistoryEntry.ValueMaxLength);
        builder.HasIndex(h => new { h.TicketId, h.OccurredAt, h.Id });

        builder.HasOne<Ticket>().WithMany()
            .HasForeignKey(h => h.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(h => h.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TicketComment>().WithMany()
            .HasForeignKey(h => h.CommentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AiRun>().WithMany()
            .HasForeignKey(h => h.RunId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TicketCommentConfiguration : IEntityTypeConfiguration<TicketComment>
{
    public void Configure(EntityTypeBuilder<TicketComment> builder)
    {
        builder.ToTable(t => t.HasCheckConstraint("CK_TicketComments_Body", "btrim(\"Body\") <> ''"));

        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Body).HasMaxLength(TicketComment.BodyMaxLength);
        builder.HasIndex(c => new { c.TicketId, c.CreatedAt });

        builder.HasOne<Ticket>().WithMany()
            .HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TicketInternalNoteConfiguration : IEntityTypeConfiguration<TicketInternalNote>
{
    public void Configure(EntityTypeBuilder<TicketInternalNote> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_TicketInternalNotes_Body", "btrim(\"Body\") <> ''");
            // What a run wrote always has the person who approved it.
            t.HasCheckConstraint(
                "CK_TicketInternalNotes_Author", "\"AuthorId\" IS NOT NULL OR \"RunId\" IS NULL");
        });

        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Body).HasMaxLength(TicketInternalNote.BodyMaxLength);
        builder.HasIndex(n => new { n.TicketId, n.CreatedAt });

        builder.HasOne<Ticket>().WithMany()
            .HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(n => n.AuthorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AiRun>().WithMany()
            .HasForeignKey(n => n.RunId).OnDelete(DeleteBehavior.Restrict);
    }
}
