using Kenny.Core.Access;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Data;

internal static class CorrespondentModel
{
    public static void Configure(ModelBuilder model)
    {
        var correspondent = model.Entity<Correspondent>();
        correspondent.ToTable("correspondents");
        correspondent.Property(c => c.Name).HasMaxLength(128);
        correspondent.Property(c => c.NormalizedName).HasMaxLength(4096);
        correspondent.Property(c => c.Revision).HasDefaultValue(1);
        correspondent.HasIndex(c => c.Name).IsUnique().HasFilter("merged_into_id IS NULL");
        correspondent.HasIndex(c => c.NormalizedName).HasDatabaseName("ix_correspondents_normalized_name");
        correspondent.HasIndex(c => c.NormalizedName).HasDatabaseName("ix_correspondents_normalized_name_trgm")
            .HasMethod("gin").HasOperators("gin_trgm_ops");
        correspondent.HasIndex(c => c.MergedIntoId);
        correspondent.HasOne(c => c.MergedInto).WithMany().HasForeignKey(c => c.MergedIntoId)
            .OnDelete(DeleteBehavior.Restrict);
        correspondent.HasMany(c => c.Aliases).WithOne().HasForeignKey(a => a.CorrespondentId)
            .OnDelete(DeleteBehavior.Cascade);

        var alias = model.Entity<CorrespondentAlias>();
        alias.ToTable("correspondent_aliases");
        alias.Property(a => a.Name).HasMaxLength(128);
        alias.Property(a => a.NormalizedName).HasMaxLength(4096);
        alias.Property(a => a.Created).HasDefaultValueSql("now()");
        alias.HasIndex(a => new { a.CorrespondentId, a.Name }).IsUnique();
        alias.HasIndex(a => a.NormalizedName).HasDatabaseName("ix_correspondent_aliases_normalized_name");
        alias.HasIndex(a => a.NormalizedName).HasDatabaseName("ix_correspondent_aliases_normalized_name_trgm")
            .HasMethod("gin").HasOperators("gin_trgm_ops");
        alias.HasIndex(a => a.ConsolidationId);

        var exclusion = model.Entity<CorrespondentMatchExclusion>();
        exclusion.ToTable("correspondent_match_exclusions", table =>
        {
            table.HasCheckConstraint("ck_correspondent_match_exclusions_pair",
                "left_correspondent_id > 0 AND right_correspondent_id > 0 AND left_correspondent_id < right_correspondent_id");
        });
        exclusion.HasIndex(e => new { e.LeftCorrespondentId, e.RightCorrespondentId }).IsUnique();
        exclusion.Property(e => e.Created).HasDefaultValueSql("now()");
        exclusion.HasOne<Correspondent>().WithMany().HasForeignKey(e => e.LeftCorrespondentId)
            .OnDelete(DeleteBehavior.Restrict);
        exclusion.HasOne<Correspondent>().WithMany().HasForeignKey(e => e.RightCorrespondentId)
            .OnDelete(DeleteBehavior.Restrict);

        var consolidation = model.Entity<CorrespondentConsolidation>();
        consolidation.ToTable("correspondent_consolidations");
        consolidation.Property(c => c.CanonicalNameBefore).HasMaxLength(128);
        consolidation.Property(c => c.CanonicalNormalizedNameBefore).HasMaxLength(4096);
        consolidation.Property(c => c.CanonicalNameAfter).HasMaxLength(128);
        consolidation.HasIndex(c => c.CanonicalId);
        consolidation.HasIndex(c => c.Created);
        consolidation.HasOne<Correspondent>().WithMany().HasForeignKey(c => c.CanonicalId)
            .OnDelete(DeleteBehavior.Restrict);
        consolidation.HasOne<Account>().WithMany().HasForeignKey(c => c.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
        consolidation.HasOne<Account>().WithMany().HasForeignKey(c => c.UndoneById)
            .OnDelete(DeleteBehavior.Restrict);
        consolidation.HasMany(c => c.Members).WithOne().HasForeignKey(m => m.ConsolidationId)
            .OnDelete(DeleteBehavior.Cascade);
        consolidation.HasMany(c => c.Documents).WithOne().HasForeignKey(d => d.ConsolidationId)
            .OnDelete(DeleteBehavior.Cascade);

        var member = model.Entity<CorrespondentConsolidationMember>();
        member.ToTable("correspondent_consolidation_members");
        member.HasKey(m => new { m.ConsolidationId, m.CorrespondentId });
        member.Property(m => m.NameBefore).HasMaxLength(128);
        member.Property(m => m.NormalizedNameBefore).HasMaxLength(4096);
        member.HasOne<Correspondent>().WithMany().HasForeignKey(m => m.CorrespondentId)
            .OnDelete(DeleteBehavior.Restrict);

        var document = model.Entity<CorrespondentConsolidationDocument>();
        document.ToTable("correspondent_consolidation_documents");
        document.HasKey(d => new { d.ConsolidationId, d.DocumentId });
        document.HasOne<Correspondent>().WithMany().HasForeignKey(d => d.CorrespondentIdBefore)
            .OnDelete(DeleteBehavior.Restrict);

        var pending = model.Entity<CorrespondentPendingMatch>();
        pending.ToTable("correspondent_pending_matches");
        pending.Property(p => p.InputName).HasMaxLength(128);
        pending.Property(p => p.NormalizedName).HasMaxLength(4096);
        pending.Property(p => p.Source).HasMaxLength(64);
        pending.Property(p => p.SourceItemId).HasMaxLength(256);
        pending.Property(p => p.CandidateIds).HasColumnType("integer[]");
        pending.Property(p => p.Created).HasDefaultValueSql("now()");
        pending.HasIndex(p => new { p.State, p.Created });
        pending.HasIndex(p => p.CorrespondentId);
        pending.HasIndex(p => new { p.CorrespondentId, p.Source, p.SourceItemId, p.InputName }).IsUnique();
        pending.HasOne<Correspondent>().WithMany().HasForeignKey(p => p.CorrespondentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
