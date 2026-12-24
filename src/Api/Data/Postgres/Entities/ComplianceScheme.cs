using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Defra.WasteOrganisations.Api.Data.Postgres.Entities;

public class ComplianceScheme : ITimestamped
{
    public Guid Id { get; set; }
    public Guid OperatorOrganisationId { get; set; }
    public string Name { get; set; } = null!; // Never null in a stored row: the column is NOT NULL
    public string Service { get; set; } = null!; // Never null in a stored row: the column is NOT NULL
    public string RegulatorNation { get; set; } = null!; // Never null in a stored row: the column is NOT NULL
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class ComplianceSchemeConfiguration : IEntityTypeConfiguration<ComplianceScheme>
{
    public void Configure(EntityTypeBuilder<ComplianceScheme> builder)
    {
        builder.ToTable("compliance_scheme");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.OperatorOrganisationId).HasColumnName("operator_organisation_id");
        builder.Property(s => s.Name).HasColumnName("name");
        builder.Property(s => s.Service).HasColumnName("service");
        builder.Property(s => s.RegulatorNation).HasColumnName("regulator_nation");
        builder.Property(s => s.ValidFrom).HasColumnName("valid_from");
        builder.Property(s => s.ValidTo).HasColumnName("valid_to");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at");

        builder
            .HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(s => s.OperatorOrganisationId)
            .OnDelete(DeleteBehavior.Restrict);

        // No HasIndex: EF Core cannot declare ux_compliance_scheme_identity, an index over lower(name)
        // (spec 0017, Decisions)
    }
}
