using MatroskaBatchFlow.Uno.Models;

namespace MatroskaBatchFlow.Uno.Contracts.Services;

/// <summary>
/// Checks for critical risks independently of regular release notifications.
/// </summary>
public interface ICriticalAdvisoryService
{
    /// <summary>
    /// Gets whether advisory checks and warnings are enabled.
    /// </summary>
    bool Enabled { get; }

    /// <summary>
    /// Gets the warnings applicable to this installation.
    /// </summary>
    IReadOnlyList<AdvisoryWarning> Warnings { get; }

    /// <summary>
    /// Raised on the UI thread when the applicable warnings change.
    /// </summary>
    event EventHandler? WarningsChanged;

    /// <summary>
    /// Gets the current refresh task. Batch processing never waits for it.
    /// </summary>
    Task PendingCheck { get; }

    /// <summary>
    /// Publishes cached warnings immediately and refreshes the manifest in the background if due.
    /// </summary>
    /// <returns>The shared check task.</returns>
    Task CheckAsync();

    /// <summary>
    /// Changes the preference, cancelling any pending request when disabled.
    /// </summary>
    /// <param name="enabled">Whether to enable critical advisories.</param>
    /// <returns>The preference save task.</returns>
    Task SetEnabledAsync(bool enabled);
}
