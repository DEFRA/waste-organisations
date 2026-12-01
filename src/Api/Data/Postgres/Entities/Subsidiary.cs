using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Defra.WasteOrganisations.Api.Data.Postgres.Entities;

// valid_from is the joiner date the request gives, so TimestampInterceptor must not set it
// (spec 0010, Decisions)
public class Subsidiary : ITimestamped
{
    public Guid Id { get; set; }
    public Guid ParentOrganisationId { get; set; }
    public Guid ChildOrganisationId { get; set; }
    public string? ExternalSubsidiaryId { get; set; }
    public string Service { get; set; } = null!; // Never null in a stored row: the column is NOT NULL
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SubsidiaryConfiguration : IEntityTypeConfiguration<Subsidiary>
{
    public void Configure(EntityTypeBuilder<Subsidiary> builder)
    {
        builder.ToTable("subsidiary");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.ParentOrganisationId).HasColumnName("parent_organisation_id");
        builder.Property(s => s.ChildOrganisationId).HasColumnName("child_organisation_id");
        builder.Property(s => s.ExternalSubsidiaryId).HasColumnName("external_subsidiary_id");
        builder.Property(s => s.Service).HasColumnName("service");
        builder.Property(s => s.ValidFrom).HasColumnName("valid_from");
        builder.Property(s => s.ValidTo).HasColumnName("valid_to");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at");

        builder
            .HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(s => s.ParentOrganisationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(s => s.ChildOrganisationId)
            .OnDelete(DeleteBehavior.Restrict);

        // A subsidiary has one current parent in a service (spec 0010, Decisions). Liquibase creates
        // the index in db.changelog-1.6.xml; declaring it keeps the model true
        builder
            .HasIndex(s => new { s.ChildOrganisationId, s.Service })
            .HasDatabaseName("ux_subsidiary_current")
            .IsUnique()
            .HasFilter("valid_to IS NULL");
    }
}
