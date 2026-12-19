# Code Style and Conventions

## General Settings
- **Charset:** UTF-8 (UTF-8 BOM for XAML files)
- **Line Endings:** CRLF (Windows style)
- **Indentation:** Spaces (not tabs, except for .sln and .plist files)
- **Trim Trailing Whitespace:** Yes
- **Insert Final Newline:** Yes

## Language-Specific Settings

### C# Files (*.cs)
- **Indent Size:** 4 spaces
- **Tab Width:** 4
- **Trim Trailing Whitespace:** False (intentionally disabled, see GitHub issue #20356)
- **End of Line:** Unset (managed by Git, see GitHub issue #1099)

### XAML Files (*.xaml)
- **Indent Size:** 4 spaces
- **Charset:** UTF-8 with BOM

### Project Files (*.csproj, *.proj, *.props, *.targets)
- **Indent Size:** 4 spaces

### JSON Files (*.json)
- **Indent Size:** 2 spaces
- **Line Endings:** LF

### YAML Files (*.yml, *.yaml)
- **Indent Size:** 2 spaces

## C# Naming Conventions

### Interfaces
- **Style:** PascalCase with "I" prefix
- **Example:** `IBatchConfiguration`, `IFileScanner`
- **Severity:** Suggestion

### Types (Classes, Structs, Enums)
- **Style:** PascalCase
- **Example:** `BatchConfiguration`, `TrackType`, `MediaInfoResult`
- **Severity:** Suggestion

### Non-Field Members (Properties, Methods, Events)
- **Style:** PascalCase
- **Example:** `DirectoryPath`, `ProcessFiles()`, `StateChanged`
- **Severity:** Suggestion

## C# Code Style

### Qualifiers
- **Avoid "this."** for fields, properties, methods, and events when not necessary
- **Severity:** Suggestion

### Directives
- **Sort using directives:** Yes
- **System.* directives first:** Yes

### Operator Placement
- **Wrap operators:** Beginning of line

### Style Preferences
- **Null-coalescing expression:** Preferred (`??`)
- **Null propagation:** Preferred (`?.`)
- **`is null` over `ReferenceEquals`:** Preferred
- **Auto-properties:** Preferred (silent)
- **Object initializers:** Preferred
- **Collection initializers:** Preferred
- **Simplified boolean expressions:** Preferred
- **Conditional over assignment:** Preferred (silent)
- **Conditional over return:** Preferred (silent)
- **Explicit tuple names:** Preferred
- **Inferred tuple names:** Preferred

## Namespace Declaration
- **Style:** File-scoped namespaces (C# 10+)
- **Example:** `namespace MatroskaBatchFlow.Core.Services;`

## Common Patterns

### Service Interfaces
Services typically have corresponding interfaces:
- Implementation: `BatchConfiguration`
- Interface: `IBatchConfiguration`

### Observable Collections
Used for UI-bound collections:
```csharp
private readonly ObservableCollection<ScannedFileInfo> _fileList = [];
```

### Property Change Notifications
Services implement `INotifyPropertyChanged`:
```csharp
public event PropertyChangedEventHandler? PropertyChanged;
```

### Documentation Comments
Use XML documentation comments for public APIs:
```csharp
/// <summary>
/// Represents the configuration for batch processing of media files.
/// </summary>
public class BatchConfiguration : IBatchConfiguration
```

- **Always open and close `<summary>` on their own lines**, even for one sentence. Never write `/// <summary>Text</summary>`.
- Write `<param>`, `<returns>`, `<exception>` and `<typeparam>` on a single line: `/// <param name="run">The finished run.</param>`.
- Document each positional record parameter with `<param>` and give the members of new enums their own `<summary>`.
- Start property summaries with "Gets", "Gets or sets" or "Gets whether".

## Testing Conventions

### Test Framework
- **Framework:** xUnit v3
- **Mocking:** NSubstitute
- **Coverage:** Coverlet

### Test File Naming
- **Pattern:** `{ClassUnderTest}Tests.cs`
- **Example:** `BatchConfigurationTests.cs`

### Test Method Naming
- **Pattern:** `MethodName_Scenario_ExpectedResult`
- **Example:** `Clear_WhenCalled_ResetsAllPropertiesAndTrackCollections`

### Test Structure
Follow AAA pattern (Arrange, Act, Assert):
```csharp
[Fact]
public void TestMethod()
{
    // Arrange
    var config = new BatchConfiguration();
    
    // Act
    config.Clear();
    
    // Assert
    Assert.Empty(config.DirectoryPath);
}
```

### Test Builders
Use builder pattern for complex test data:
```csharp
var audioTrackInfo = new MediaInfoResultBuilder()
    .WithCreatingLibrary()
    .AddTrackOfType(TrackType.Audio)
    .Build();
```

## Nullable Reference Types
- **Enabled:** Yes (`<Nullable>enable</Nullable>`)
- Use nullable annotations (`?`) appropriately
- Follow null-safety best practices

## Implicit Usings
- **Enabled:** Yes (`<ImplicitUsings>enable</ImplicitUsings>`)
- Common namespaces are automatically imported

## Control Flow Patterns

### Braces for `if` statements
Use braces by default. A simple guard with no `else` may omit braces if its entire body is a single `return`, `throw`, or `continue` statement. Braces are also fine for these guards. Use braces when a branch does work (such as assigning a value, logging, or calling a service), even for one statement.

### Keep conditions focused
Give each guard one clear reason to stop. Split independent validation rules into separate guards or named helpers rather than chaining them into a single `if`. Keep mutations such as `seenIds.Add(id)` in their own statement or guard, not buried among unrelated checks.

```csharp
if (!seenIds.Add(advisory.Id))
    throw new JsonException(InvalidAdvisoryMessage);

ValidateTargets(advisory.AffectedTargets);
ValidateText(advisory);
ValidateVersionRange(advisory);
```

### Early Returns
- **Prefer guard clauses** with early returns over nested conditionals
- **Keep returns simple** - avoid complex expressions in return statements
- **Extract complex values** to variables before returning

**Example:**
```csharp
// ✅ Preferred: Early return with guard clause
public void MarkFileAsStale(Guid fileId)
{
    if (!_staleFileIds.Add(fileId))
        return;
    
    var file = _fileList.FirstOrDefault(f => f.Id == fileId);
    if (file != null)
    {
        LogFileMarkedAsStale(file.Path);
    }
}

// ❌ Avoid: Nested conditionals
public void MarkFileAsStale(Guid fileId)
{
    if (_staleFileIds.Add(fileId))
    {
        var file = _fileList.FirstOrDefault(f => f.Id == fileId);
        if (file != null)
        {
            LogFileMarkedAsStale(file.Path);
        }
    }
}
```

### Exception Throwing
- **Prefer built-in ThrowIf methods** when available (.NET 6+)
- When no `ThrowIf` helper fits, a single `throw` follows the guard clause rule above.
- Use guard clauses for parameter validation

**Example:**
```csharp
// ✅ Most preferred: Built-in ThrowIf methods (.NET 6+)
ArgumentNullException.ThrowIfNull(value);
ArgumentOutOfRangeException.ThrowIfNegative(count);
ArgumentOutOfRangeException.ThrowIfZero(count);
ArgumentException.ThrowIfNullOrEmpty(path);
ArgumentException.ThrowIfNullOrWhiteSpace(input);

// ✅ Acceptable: Single-line throw without braces (when ThrowIf not available)
if (value == null)
    throw new ArgumentNullException(nameof(value));

```

### Complex LINQ Queries
- **Extract to variables** instead of inlining complex multi-line queries in control structures
- Improves readability and debuggability

**Example:**
```csharp
// ✅ Preferred: Extract query to variable
var processedFileReports = report.FileReports
    .Where(r => r.Status == ProcessingStatus.Succeeded || 
                r.Status == ProcessingStatus.SucceededWithWarnings);

foreach (var fileReport in processedFileReports)
{
    // ...
}

// ❌ Avoid: Inline multi-line query
foreach (var fileReport in report.FileReports.Where(r => 
    r.Status == ProcessingStatus.Succeeded || 
    r.Status == ProcessingStatus.SucceededWithWarnings))
{
    // ...
}
```
