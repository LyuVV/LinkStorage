using System.Text.Json;
using LinkStorage.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LinkStorage.Web.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ValueConverter<Dictionary<string, Dictionary<string, string>>, string> ProfessionsConverter = new(
        value => JsonSerializer.Serialize(value, JsonOptions),
        value => string.IsNullOrWhiteSpace(value)
            ? new Dictionary<string, Dictionary<string, string>>()
            : JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(value, JsonOptions)!);
    private static readonly ValueComparer<Dictionary<string, Dictionary<string, string>>> ProfessionsComparer = new(
        (left, right) => JsonSerializer.Serialize(left, JsonOptions) == JsonSerializer.Serialize(right, JsonOptions),
        value => JsonSerializer.Serialize(value, JsonOptions).GetHashCode(StringComparison.Ordinal),
        value => JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
            JsonSerializer.Serialize(value, JsonOptions), JsonOptions)!);

    public DbSet<Link> Links => Set<Link>();
    public DbSet<LinkType> LinkTypes => Set<LinkType>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<ReadingList> ReadingLists => Set<ReadingList>();
    public DbSet<ReadingListItem> ReadingListItems => Set<ReadingListItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureNamed<LinkType>(modelBuilder);
        ConfigureNamed<Tag>(modelBuilder);
        ConfigureNamed<Topic>(modelBuilder);

        modelBuilder.Entity<Person>(entity =>
        {
            entity.Property(x => x.LastName).IsRequired().HasMaxLength(100);
            entity.Property(x => x.FirstName).IsRequired().HasMaxLength(100);
            entity.Property(x => x.MiddleName).HasMaxLength(100);
            entity.Property(x => x.BirthPlace).HasMaxLength(200);
            entity.Property(x => x.Nationality).HasMaxLength(100);
            entity.Property(x => x.Citizenship).HasMaxLength(100);
            entity.Property(x => x.Gender).IsRequired().HasMaxLength(50);
            entity.Property(x => x.Bio).HasMaxLength(2000);
            entity.Property(x => x.PhotoPath).HasMaxLength(Person.PhotoPathMaxLength);
            entity.Ignore(x => x.FullName);
            entity.HasIndex(x => new { x.LastName, x.FirstName });
            entity.HasIndex(x => x.FirstName);
            entity.OwnsOne(x => x.Profile, builder =>
            {
                builder.ToJson();
                builder.Property(x => x.Professions)
                    .HasConversion(ProfessionsConverter)
                    .Metadata.SetValueComparer(ProfessionsComparer);
            });
        });

        modelBuilder.Entity<Link>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Url).IsRequired().HasMaxLength(2048);
            entity.Property(x => x.Title).IsRequired().HasMaxLength(300);
            entity.Property(x => x.Description).HasMaxLength(4000);
            entity.Property(x => x.Language).HasMaxLength(50);
            entity.Property(x => x.ImagePath).HasMaxLength(Link.ImagePathMaxLength);

            entity.HasOne(x => x.LinkType)
                .WithMany(x => x.Links)
                .HasForeignKey(x => x.LinkTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(x => x.Tags).WithMany(x => x.Links).UsingEntity<LinkTag>(
                j => j.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade),
                j => j.HasOne(x => x.Link).WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade));

            entity.HasMany(x => x.People).WithMany(x => x.Links).UsingEntity<LinkPerson>(
                j => j.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade),
                j => j.HasOne(x => x.Link).WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade));

            entity.HasMany(x => x.Topics).WithMany(x => x.Links).UsingEntity<LinkTopic>(
                j => j.HasOne(x => x.Topic).WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Cascade),
                j => j.HasOne(x => x.Link).WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade));
        });

        modelBuilder.Entity<ReadingList>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(150);
            entity.Property(x => x.Description).HasMaxLength(2000);
        });

        modelBuilder.Entity<ReadingListItem>(entity =>
        {
            entity.HasKey(x => new { x.ReadingListId, x.LinkId });
            entity.HasOne(x => x.ReadingList)
                .WithMany(x => x.Items)
                .HasForeignKey(x => x.ReadingListId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Link)
                .WithMany(x => x.ReadingListItems)
                .HasForeignKey(x => x.LinkId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Person>()
            .HasMany(x => x.Tags)
            .WithMany(x => x.People)
            .UsingEntity<PersonTag>(
                j => j.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Cascade),
                j => j.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade));

        modelBuilder.Entity<LinkTag>().HasKey(x => new { x.LinkId, x.TagId });
        modelBuilder.Entity<LinkPerson>().HasKey(x => new { x.LinkId, x.PersonId });
        modelBuilder.Entity<LinkTopic>().HasKey(x => new { x.LinkId, x.TopicId });
        modelBuilder.Entity<PersonTag>().HasKey(x => new { x.PersonId, x.TagId });
    }

    private static void ConfigureNamed<T>(ModelBuilder modelBuilder) where T : class, INamedEntity
    {
        modelBuilder.Entity<T>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(150);
            entity.HasIndex(x => x.Name).IsUnique();
        });
    }
}
