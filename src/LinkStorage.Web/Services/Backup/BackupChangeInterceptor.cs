using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LinkStorage.Web.Services.Backup;

public sealed class BackupChangeInterceptor : SaveChangesInterceptor
{
    private readonly IBackupService _backups;

    public BackupChangeInterceptor(IBackupService backups)
    {
        _backups = backups;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        int saved = base.SavedChanges(eventData, result);
        if (result > 0)
        {
            _backups.NotifyChanged();
        }

        return saved;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        int saved = await base.SavedChangesAsync(eventData, result, cancellationToken);
        if (result > 0)
        {
            _backups.NotifyChanged();
        }

        return saved;
    }
}
