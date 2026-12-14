using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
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
        });

        builder.HasIndex(t => t.Number).IsUnique();

        // The two list queries: everything, and one requester's tickets, newest first.
        builder.HasIndex(t => new { t.CreatedAt, t.Id });
        builder.HasIndex(t => new { t.RequesterId, t.CreatedAt, t.Id });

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
            t.HasCheckConstraint("CK_TicketHistory_EventType", "\"EventType\" IN (1)"));

        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.Property(h => h.OldValue).HasMaxLength(TicketHistoryEntry.ValueMaxLength);
        builder.Property(h => h.NewValue).HasMaxLength(TicketHistoryEntry.ValueMaxLength);
        builder.HasIndex(h => new { h.TicketId, h.OccurredAt, h.Id });

        builder.HasOne<Ticket>().WithMany()
            .HasForeignKey(h => h.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(h => h.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
