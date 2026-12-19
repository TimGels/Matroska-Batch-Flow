namespace MatroskaBatchFlow.Uno.Contracts.Services;

/// <summary>
/// Stores a snapshot whose fields must be read and written together across app instances.
/// </summary>
/// <typeparam name="T">The snapshot type.</typeparam>
public interface ISnapshotStore<T> : IOptions<T> where T : class
{
    /// <summary>
    /// Reloads the current snapshot under the shared file lock.
    /// </summary>
    /// <returns>The persisted snapshot, or the default snapshot for a missing or invalid file.</returns>
    Task<T> ReadSnapshotAsync();

    /// <summary>
    /// Reloads the latest snapshot, applies the change and writes the entire result if changed under one file lock.
    /// </summary>
    /// <param name="update">The change to apply to the latest snapshot.</param>
    /// <returns>A task that completes when the snapshot is saved.</returns>
    Task UpdateSnapshotAsync(Action<T> update);
}
