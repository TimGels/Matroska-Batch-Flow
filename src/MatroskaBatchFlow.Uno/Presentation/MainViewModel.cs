using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.FileValidation;
using MatroskaBatchFlow.Core.Services.Processing;
using MatroskaBatchFlow.Uno.Contracts.Services;
using MatroskaBatchFlow.Uno.Helpers;
using MatroskaBatchFlow.Uno.Messages;
using MatroskaBatchFlow.Uno.Models;

namespace MatroskaBatchFlow.Uno.Presentation;

public partial class MainViewModel : ObservableObject
{
    /// <summary>
    /// Minimum time the processing overlay stays visible, preventing a flash for batches that finish almost instantly.
    /// </summary>
    private static readonly TimeSpan MinOverlayDuration = TimeSpan.FromMilliseconds(500);

    private readonly IBatchConfiguration _batchConfiguration;
    private readonly IBatchReportStore _batchReportStore;
    private readonly IFileProcessingOrchestrator _orchestrator;
    private readonly IMkvPropeditArgumentsGenerator _mkvPropeditArgumentsBuilder;
    private readonly IValidationStateService _validationStateService;
    private readonly IUIPreferencesService _uiPreferences;
    private readonly IScannedFileInfoPathComparer _pathComparer;
    private readonly ITaskbarProgressService _taskbarProgress;
    private readonly IBatchOperationGate _operationGate;
    private readonly IExternalLinkService _externalLinkService;
    private readonly IBatchHistoryService _batchHistory;
    private readonly ICriticalAdvisoryService _advisories;
    private readonly ILogger<MainViewModel> _logger;
    private CancellationTokenSource _processingCts = new();

    [ObservableProperty]
    public partial bool IsBackEnabled { get; set; }

    [ObservableProperty]
    public partial object? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProcessBatch))]
    [NotifyPropertyChangedFor(nameof(Availability))]
    public partial bool HasFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProcessBatch))]
    [NotifyPropertyChangedFor(nameof(Availability))]
    public partial bool HasConfiguredChanges { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProcessBatch))]
    [NotifyPropertyChangedFor(nameof(Availability))]
    [NotifyPropertyChangedFor(nameof(ShowReviewFileChecks))]
    public partial bool HasNoBlockingErrors { get; set; } = true;

    /// <summary>
    /// Gets or sets whether validation has any findings, blocking or not.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Availability))]
    [NotifyPropertyChangedFor(nameof(ShowReviewFileChecks))]
    public partial bool HasFileCheckFindings { get; set; }

    /// <summary>
    /// Gets or sets whether the Validation page is shown, which hides the review banner.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReviewFileChecks))]
    public partial bool IsViewingFileChecks { get; set; }

    private bool IsBlockedByValidation => !HasNoBlockingErrors;

    /// <summary>
    /// Gets whether the review banner with a button that opens the Validation page is shown: checks block the batch,
    /// the Validation page is not already shown and no batch operation is running.
    /// </summary>
    public bool ShowReviewFileChecks => HasFileCheckFindings && IsBlockedByValidation
        && !IsViewingFileChecks && !IsBatchOperationRunning;

    /// <summary>
    /// Gets or sets the number of unsupported files and of distinct blocking checks other than the file format,
    /// used for the availability text and review banner action.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Availability))]
    public partial (int UnsupportedFiles, int OtherChecks) Blockers { get; set; }

    /// <summary>
    /// Gets whether a batch operation (import, removal, revalidation or processing) is running.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProcessBatch))]
    [NotifyPropertyChangedFor(nameof(Availability))]
    [NotifyPropertyChangedFor(nameof(ShowReviewFileChecks))]
    public partial bool IsBatchOperationRunning { get; set; }

    private bool IsBatchAvailable => HasFiles && HasNoBlockingErrors && !IsBatchOperationRunning;

    /// <summary>
    /// Gets whether the batch can be processed. Requires files to be present, at least one
    /// configured change, no blocking validation errors, and no other batch operation running.
    /// </summary>
    public bool CanProcessBatch => IsBatchAvailable && HasConfiguredChanges;

    /// <summary>
    /// Identifies why the batch is ready or unavailable; <see cref="CanProcessBatch"/> controls whether edits can be applied.
    /// </summary>
    /// <remarks>
    /// An empty batch or a running operation takes precedence over validation. Blocking findings are
    /// reported before missing edits so the user can review them even before choosing a change.
    /// </remarks>
    public BatchAvailability Availability
    {
        get
        {
            if (!HasFiles)
                return new(BatchAvailabilityReason.NoFiles);

            if (IsBatchOperationRunning)
                return new(BatchAvailabilityReason.Busy);

            if (IsBlockedByValidation)
                return GetBlockingAvailability();

            if (!HasConfiguredChanges)
                return new(BatchAvailabilityReason.NoChanges);

            return new(HasFileCheckFindings ? BatchAvailabilityReason.ReadyWithAdvisories : BatchAvailabilityReason.Ready);
        }
    }

    /// <summary>
    /// Reports unsupported files first. Otherwise, reports the number of distinct blocking checks,
    /// not the number of files involved in those checks.
    /// </summary>
    /// <returns>The availability with its reason and the matching count.</returns>
    private BatchAvailability GetBlockingAvailability()
    {
        if (Blockers.UnsupportedFiles > 0)
            return new(BatchAvailabilityReason.UnsupportedFiles, Blockers.UnsupportedFiles);

        if (Blockers.OtherChecks > 0)
            return new(BatchAvailabilityReason.BlockingChecks, Blockers.OtherChecks);

        return new(BatchAvailabilityReason.ValidationBlocked);
    }

    /// <summary>
    /// Opens the Validation page with all checks, starting at the most important one.
    /// </summary>
    [RelayCommand]
    private void ReviewFileChecks()
    {
        NavigationService.NavigateTo(typeof(ValidationViewModel).FullName!, new FileCheckVisit());
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInteractionEnabled))]
    public partial bool IsProcessing { get; set; }

    /// <summary>
    /// Gets whether cancellation of the running batch was requested.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCancelling { get; set; }

    /// <summary>
    /// Gets the state of the overlay shown while the batch is being processed.
    /// </summary>
    [ObservableProperty]
    public partial OperationOverlayState ProcessingOverlay { get; set; } = OperationOverlayState.Inactive;

    /// <summary>
    /// Gets whether navigation and commands can be used. Keep the configuration stable during processing.
    /// </summary>
    public bool IsInteractionEnabled => !IsProcessing;

    /// <summary>
    /// Gets critical application warnings, independent of batch validation.
    /// </summary>
    public IReadOnlyList<AdvisoryWarning> AdvisoryWarnings => _advisories.Warnings;

    /// <summary>
    /// Gets whether to show the critical advisory button in the command bar.
    /// </summary>
    public bool HasAdvisoryWarnings => AdvisoryWarnings.Count != 0;

    /// <summary>
    /// Gets or sets the current batch summary shown in the UI.
    /// </summary>
    [ObservableProperty]
    public partial BatchExecutionReport? BatchReport { get; set; }

    /// <summary>
    /// Gets a value indicating whether the log viewer tab should be visible.
    /// </summary>
    public bool EnableLoggingView => _uiPreferences.EnableLoggingView;


    /// <summary>
    /// Gets whether the command preview button should be shown.
    /// </summary>
    public bool ShowMkvpropeditArguments => _uiPreferences.ShowMkvpropeditArguments;

    public INavigationService NavigationService { get; }
    public INavigationViewService NavigationViewService { get; }
    public ICommand GenerateMkvpropeditArgumentsCommand { get; }
    public ICommand ProcessBatchCommand { get; }
    public IRelayCommand CancelProcessingCommand { get; }

    public MainViewModel(
        IBatchConfiguration batchConfiguration,
        INavigationService navigationService,
        INavigationViewService navigationViewService,
        IFileProcessingOrchestrator orchestrator,
        IBatchReportStore batchResultStore,
        IMkvPropeditArgumentsGenerator argumentsService,
        IValidationStateService validationStateService,
        IUIPreferencesService uiPreferences,
        IScannedFileInfoPathComparer pathComparer,
        ITaskbarProgressService taskbarProgress,
        IBatchOperationGate operationGate,
        IExternalLinkService externalLinkService,
        IBatchHistoryService batchHistory,
        ICriticalAdvisoryService advisories,
        ILogger<MainViewModel> logger)
    {
        _batchConfiguration = batchConfiguration;
        _orchestrator = orchestrator;
        _batchReportStore = batchResultStore;
        _batchHistory = batchHistory;
        _advisories = advisories;
        _mkvPropeditArgumentsBuilder = argumentsService;
        _validationStateService = validationStateService;
        _uiPreferences = uiPreferences;
        _pathComparer = pathComparer;
        _taskbarProgress = taskbarProgress;
        _operationGate = operationGate;
        _externalLinkService = externalLinkService;
        _logger = logger;

        NavigationService = navigationService;
        NavigationViewService = navigationViewService;

        GenerateMkvpropeditArgumentsCommand = new RelayCommand(GenerateMkvpropeditArgumentsHandler);
        ProcessBatchCommand = new AsyncRelayCommand(ProcessBatchAsync);
        CancelProcessingCommand = new RelayCommand(CancelProcessing, CanCancelProcessing);

        NavigationService.Navigated += OnNavigated;
        _batchConfiguration.StateChanged += BatchConfigurationOnStateChangedHandler;
        _validationStateService.StateChanged += OnValidationStateChanged;
        _uiPreferences.PropertyChanged += OnUIPreferencesChanged;
        _operationGate.IsBusyChanged += OnOperationGateChanged;
        _advisories.WarningsChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(AdvisoryWarnings));
            OnPropertyChanged(nameof(HasAdvisoryWarnings));
        };

        BatchReport = _batchReportStore.ActiveBatch;

        // Initialize state properties based on current batch/validation state
        OnValidationStateChanged(this, EventArgs.Empty);
        BatchConfigurationOnStateChangedHandler(this, EventArgs.Empty);
        OnOperationGateChanged(this, EventArgs.Empty);
    }

    private void OnOperationGateChanged(object? sender, EventArgs e)
    {
        IsBatchOperationRunning = _operationGate.IsBusy;
    }

    /// <summary>
    /// Opens the website page that explains how to support the project.
    /// </summary>
    /// <returns>A task that completes when the browser has been asked to open the page.</returns>
    [RelayCommand]
    private Task OpenSupportPageAsync() => _externalLinkService.OpenAsync(ProjectLinks.SupportPage);

    internal Task OpenAdvisoryLinkAsync(Uri destination) => _externalLinkService.OpenAsync(destination);

    private void OnUIPreferencesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IUIPreferencesService.EnableLoggingView))
        {
            OnPropertyChanged(nameof(EnableLoggingView));
        }
        else if (e.PropertyName == nameof(IUIPreferencesService.ShowMkvpropeditArguments))
        {
            OnPropertyChanged(nameof(ShowMkvpropeditArguments));
        }
    }

    /// <summary>
    /// Requests cancellation of the running batch. The file being processed is finished first, then the remaining files are skipped.
    /// </summary>
    private void CancelProcessing()
    {
        if (!CanCancelProcessing())
            return;

        LogBatchCancellationRequested();
        IsCancelling = true;
        _taskbarProgress.SetPaused();

        if (BatchReport is not null)
            UpdateProcessingProgress(BatchReport);

        _processingCts.Cancel();
    }

    private bool CanCancelProcessing() => IsProcessing && !IsCancelling;

    partial void OnIsProcessingChanged(bool value) => CancelProcessingCommand.NotifyCanExecuteChanged();

    partial void OnIsCancellingChanged(bool value) => CancelProcessingCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Processes the batch of files based on the current batch configuration, asynchronously.
    /// </summary>
    /// <remarks>
    /// Must be started on the UI thread: progress and status changes of the batch report are raised on the captured
    /// context and drive the processing overlay and taskbar progress.
    /// </remarks>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    private async Task ProcessBatchAsync()
    {
        // Processing builds each file's arguments from the live configuration, so it must not overlap an import or
        // other pipeline run. It does not wait for one either, because the batch would then contain changes the
        // user has not reviewed. All checks below run while the gate is held.
        if (!_operationGate.TryEnter(out var gateHandle))
        {
            LogBatchProcessingBlocked();
            WeakReferenceMessenger.Default.Send(new DialogMessage(
                "Info",
                "Files are still being added, removed or validated. Process the batch when that has finished."));
            return;
        }

        using (gateHandle)
        {
            await ProcessBatchWhileGateHeldAsync();
        }
    }

    /// <summary>
    /// Validates and processes the batch. Must only be called while the <see cref="IBatchOperationGate"/> is held.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    private async Task ProcessBatchWhileGateHeldAsync()
    {
        if (_batchConfiguration.FileList.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(
                new DialogMessage("Info", "FileInfo list is empty. Please add files to process."));
            return;
        }

        if (_validationStateService.HasBlockingErrors)
        {
            const string blockingErrorsMessage = "Resolve the validation errors before processing the batch.";
            LogBatchProcessingAborted(blockingErrorsMessage);
            WeakReferenceMessenger.Default.Send(new DialogMessage("Error", blockingErrorsMessage));
            return;
        }

        // Build preview commands via central arguments service.
        var commands = _mkvPropeditArgumentsBuilder.BuildBatchArguments(_batchConfiguration);
        var (isValid, errorMessage) = ValidateMkvpropeditArguments(commands);
        if (!isValid)
        {
            LogBatchProcessingAborted(errorMessage);
            WeakReferenceMessenger.Default.Send(new DialogMessage("Error", errorMessage));
            return;
        }

        _batchReportStore.Reset();

        var batch = _batchReportStore.CreateBatch();
        _batchReportStore.SetActiveBatch(batch);
        BatchReport = batch;

        _processingCts.Dispose();
        _processingCts = new CancellationTokenSource();

        IsCancelling = false;
        IsProcessing = true;
        batch.PropertyChanged += OnProcessingBatchPropertyChanged;
        UpdateProcessingProgress(batch);
        var overlayStartedTicks = Stopwatch.GetTimestamp();

        DialogMessage outcome;
        try
        {
            // Let the overlay render before files are enrolled and the first file is started on this thread.
            await Task.Yield();
            await _orchestrator.ProcessAllAsync(_batchConfiguration.FileList, _processingCts.Token);

            MarkProcessedFilesAsStale(batch);
            outcome = SummarizeOutcome(batch);
        }
        catch (OperationCanceledException)
        {
            LogBatchProcessingCancelled();
            outcome = new DialogMessage("Cancelled", "Batch processing was cancelled.");
        }
        catch (Exception ex)
        {
            LogBatchProcessingError(ex);
            outcome = new DialogMessage("Error", $"Unexpected error: {ex.Message}");
        }
        finally
        {
            batch.PropertyChanged -= OnProcessingBatchPropertyChanged;

            var remaining = MinOverlayDuration - Stopwatch.GetElapsedTime(overlayStartedTicks);
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining);

            ProcessingOverlay = OperationOverlayState.Inactive;
            _taskbarProgress.Clear();
            IsCancelling = false;
            IsProcessing = false;
        }

        if (batch.FileReports.Count > 0)
            await _batchHistory.AddAsync(BatchRunRecord.From(batch, DateTimeOffset.Now));

        // Shown after the overlay is hidden, so the dialog is not briefly stacked on top of it.
        WeakReferenceMessenger.Default.Send(outcome);
    }

    /// <summary>
    /// Marks successfully processed files as stale, so they are re-scanned before the next validation.
    /// </summary>
    /// <param name="batch">The batch that was processed.</param>
    private void MarkProcessedFilesAsStale(BatchExecutionReport batch)
    {
        var processedFileReports = batch.FileReports.Where(r => r.Status == ProcessingStatus.Succeeded || r.Status == ProcessingStatus.SucceededWithWarnings);

        foreach (var fileReport in processedFileReports)
        {
            var file = _batchConfiguration.FileList.FirstOrDefault(f => _pathComparer.PathEquals(f.Path, fileReport.Path));
            if (file != null)
            {
                _batchConfiguration.MarkFileAsStale(file.Id);
            }
        }
    }

    /// <summary>
    /// Updates the processing overlay and taskbar progress when the progress of the running batch changes.
    /// </summary>
    private void OnProcessingBatchPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not BatchExecutionReport batch)
            return;

        if (e.PropertyName is nameof(BatchExecutionReport.OverallProgress)
            or nameof(BatchExecutionReport.CurrentFile)
            or nameof(BatchExecutionReport.Completed)
            or nameof(BatchExecutionReport.Total))
        {
            UpdateProcessingProgress(batch);
        }
    }

    /// <summary>
    /// Builds the processing overlay state from the batch report and mirrors the overall progress on the taskbar.
    /// </summary>
    /// <param name="batch">The batch that is being processed.</param>
    private void UpdateProcessingProgress(BatchExecutionReport batch)
    {
        var currentFile = batch.CurrentFile;
        var fileNumber = Math.Min(batch.Completed + (currentFile is null ? 0 : 1), batch.Total);

        var detail = string.Empty;
        if (currentFile is not null)
        {
            var fileName = System.IO.Path.GetFileName(currentFile.Path);
            detail = currentFile.Progress is int percent ? $"{fileName} ({percent}%)" : fileName;
        }

        ProcessingOverlay = new OperationOverlayState(
            IsCancelling ? "Cancelling after the current file…" : "Processing files…",
            IsIndeterminate: false,
            Current: fileNumber,
            Total: batch.Total,
            BlocksInput: true)
        {
            Detail = detail,
            Progress = batch.OverallProgress,
            IsCancelling = IsCancelling
        };

        _taskbarProgress.SetProgress(batch.OverallProgress);
    }

    /// <summary>
    /// Builds the dialog that summarizes the outcome of the batch processing.
    /// </summary>
    /// <param name="report">The batch that was processed.</param>
    /// <returns>The dialog message to show.</returns>
    private static DialogMessage SummarizeOutcome(BatchExecutionReport report)
    {
        var failures = report.FileReports
            .Where(r => r.Status == ProcessingStatus.Failed)
            .Select(r => $"{r.Path} => {string.Join("; ", r.Errors)}")
            .ToList();

        if (report.Canceled > 0)
        {
            var message = $"Processing was cancelled. {report.Canceled} of {report.Total} files were not processed.";
            if (failures.Count > 0)
            {
                message += $"{Environment.NewLine}{Environment.NewLine}Failed:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}";
            }

            return new DialogMessage("Batch Cancelled", message);
        }

        if (failures.Count > 0)
        {
            return new DialogMessage("Batch Completed with Errors", string.Join(Environment.NewLine, failures));
        }

        if (report.Warnings > 0)
        {
            var warns = report.FileReports
                .Where(r => r.Status == ProcessingStatus.SucceededWithWarnings)
                .Select(r => $"{r.Path} => {string.Join("; ", r.Warnings)}");

            return new DialogMessage("Batch Completed with Warnings", string.Join(Environment.NewLine, warns));
        }

        return new DialogMessage("Batch Completed", "All files processed successfully.");
    }

    /// <summary>
    /// Generates MKVPropEdit command arguments and displays them in a dialog.
    /// </summary>
    private void GenerateMkvpropeditArgumentsHandler()
    {
        var commands = _mkvPropeditArgumentsBuilder.BuildBatchArguments(_batchConfiguration);

        if (commands.All(arg => string.IsNullOrWhiteSpace(arg)))
        {
            WeakReferenceMessenger.Default.Send(
                new DialogMessage("Error", "No valid mkvpropedit commands could be generated."));
            return;
        }

        var argumentsString = string.Join(Environment.NewLine + Environment.NewLine, commands);
        WeakReferenceMessenger.Default.Send(new MkvPropeditArgumentsDialogMessage(argumentsString));
        _batchConfiguration.MkvpropeditArguments = argumentsString;
    }

    private void OnNavigated(object sender, NavigationEventArgs eventArgs)
    {
        IsBackEnabled = NavigationService.CanGoBack;
        IsViewingFileChecks = eventArgs.SourcePageType == typeof(ValidationPage);
        if (eventArgs.SourcePageType == typeof(SettingsPage))
        {
            Selected = NavigationViewService.SettingsItem;

            return;
        }

        Selected = NavigationViewService.GetSelectedItem(eventArgs.SourcePageType);
    }

    /// <summary>
    /// Handles validation state changes to update file presence and blocking error state.
    /// </summary>
    private void OnValidationStateChanged(object? sender, EventArgs e)
    {
        HasFiles = _batchConfiguration.FileList.Count > 0;
        Blockers = FileCheckSummary.CountBlockers(_validationStateService.CurrentResults);
        HasNoBlockingErrors = !_validationStateService.HasBlockingErrors;
        HasFileCheckFindings = _validationStateService.HasResults;
    }

    /// <summary>
    /// Handles the <see cref="IBatchConfiguration.StateChanged"/> event to update whether
    /// any configured changes (mkvpropedit arguments) exist.
    /// </summary>
    /// <param name="sender">The source of the event. This can be <see langword="null"/>.</param>
    /// <param name="eventArgs">The event data associated with the state change.</param>
    private void BatchConfigurationOnStateChangedHandler(object? sender, EventArgs eventArgs)
    {
        var commands = _mkvPropeditArgumentsBuilder.BuildBatchArguments(_batchConfiguration);
        (bool isValid, _) = ValidateMkvpropeditArguments(commands);
        HasConfiguredChanges = isValid;
    }

    /// <summary>
    /// Validates the provided MKVPropEdit command arguments to ensure they are valid.
    /// </summary>
    /// <param name="commands">An array of command arguments to validate.</param>
    /// <returns>A tuple where the first value is <see langword="true"/> if all arguments are valid; otherwise, <see
    /// langword="false"/>. The second value contains an error message if validation fails, or an empty string if
    /// validation succeeds.</returns>
    private static (bool, string) ValidateMkvpropeditArguments(string[] commands)
    {
        if (commands is { Length: 0 })
        {
            return (false, "No commands to process.");
        }

        if (commands.All(arg => string.IsNullOrWhiteSpace(arg)))
        {
            return (false, "No valid mkvpropedit commands could be generated.");
        }

        // Valid if at least one file has modifications (non-empty command)
        // Empty strings represent files with no modifications, which is expected behavior
        return (true, string.Empty);
    }
}
