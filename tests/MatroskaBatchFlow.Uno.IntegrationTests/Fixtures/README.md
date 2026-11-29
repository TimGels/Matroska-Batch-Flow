# Bundled binary compatibility fixture

The compatibility tests scan both fixtures with bundled MediaInfo on Windows and Linux. They also edit a temporary copy of each fixture with bundled mkvpropedit on Windows. The tests are skipped on platforms without the respective bundled binary.

For PRs that trigger the build and test workflow, the checks list shows three separate jobs: **Bundled MediaInfo compatibility (Linux)**, **Bundled MediaInfo compatibility (Windows)**, and **Bundled mkvpropedit compatibility (Windows)**. Each job runs two cases, one per fixture.

Keep the fixtures as `None` items with `CopyToOutputDirectory` in the test project. Uno also copies `Content` items into a folder named after the project, which would collide with the extensionless test executable on Linux and macOS.

`BundledBinaryCompatibility.Ffmpeg.mkv` contains half a second of black video, two generated tones, and two handwritten subtitle cues. Distinct names, languages, and flags make it possible to spot edits to the wrong track. The tests use the checked-in file directly, so CI does not need FFmpeg.

To regenerate it with FFmpeg (tested with 6.1), run this PowerShell from this directory:

```powershell
$temp = [IO.Directory]::CreateTempSubdirectory('MatroskaBatchFlow-fixture-')
try {
    $subtitle1 = Join-Path $temp.FullName 'subtitle1.srt'
    $subtitle2 = Join-Path $temp.FullName 'subtitle2.srt'
    Set-Content -LiteralPath $subtitle1 -Encoding ascii -Value @('1', '00:00:00,000 --> 00:00:00,400', 'Synthetic subtitle one', '')
    Set-Content -LiteralPath $subtitle2 -Encoding ascii -Value @('1', '00:00:00,000 --> 00:00:00,400', 'Synthetic subtitle two', '')
    $fixture = Join-Path $temp.FullName 'fixture.mkv'

    ffmpeg -hide_banner -loglevel error `
        -f lavfi -i 'color=c=black:s=16x16:d=0.5' `
        -f lavfi -i 'sine=frequency=440:sample_rate=8000:duration=0.5' `
        -f lavfi -i 'sine=frequency=880:sample_rate=8000:duration=0.5' `
        -i $subtitle1 -i $subtitle2 `
        -map 0:v -map 1:a -map 2:a -map 3:s -map 4:s `
        -c:v mpeg4 -c:a flac -c:s srt -fflags +bitexact -default_mode passthrough `
        -metadata 'title=Fixture title' `
        -metadata:s:v:0 'title=Black video' -metadata:s:v:0 'language=eng' `
        -metadata:s:a:0 'title=Low tone' -metadata:s:a:0 'language=eng' `
        -metadata:s:a:1 'title=High tone' -metadata:s:a:1 'language=jpn' `
        -metadata:s:s:0 'title=First caption' -metadata:s:s:0 'language=eng' `
        -metadata:s:s:1 'title=Second caption' -metadata:s:s:1 'language=fra' `
        -disposition:v:0 default -disposition:a:0 default -disposition:a:1 0 `
        -disposition:s:0 0 -disposition:s:1 default+forced $fixture
    if ($LASTEXITCODE -ne 0) { throw "FFmpeg failed with exit code $LASTEXITCODE." }
    Copy-Item -LiteralPath $fixture -Destination '.\BundledBinaryCompatibility.Ffmpeg.mkv' -Force
} finally {
    $temp.Delete($true)
}
```

## mkvmerge fixture

`BundledBinaryCompatibility.Mkvmerge.mkv` has the same tracks and metadata, remuxed by mkvmerge. Most users' files come from mkvmerge, which writes a different header layout than FFmpeg: EBML void padding that mkvpropedit can edit in place, IETF BCP 47 language elements next to the legacy ones, track tags and a Chapters element. The tests run against both fixtures with the same expectations.

To regenerate it with mkvmerge (tested with v90.0), run this PowerShell from this directory after the FFmpeg fixture exists. `--deterministic` makes the output reproducible.

```powershell
$temp = [IO.Directory]::CreateTempSubdirectory('MatroskaBatchFlow-fixture-')
try {
    $fixture = Join-Path $temp.FullName 'fixture.mkv'
    mkvmerge --quiet --deterministic MatroskaBatchFlow --output $fixture `
        --title 'Fixture title' --generate-chapters interval:250ms `
        --track-name 0:'Black video' --language 0:eng --default-track-flag 0:yes `
        --track-name 1:'Low tone' --language 1:eng --default-track-flag 1:yes `
        --track-name 2:'High tone' --language 2:jpn --default-track-flag 2:no `
        --track-name 3:'First caption' --language 3:eng --default-track-flag 3:no --forced-display-flag 3:no `
        --track-name 4:'Second caption' --language 4:fra --default-track-flag 4:yes --forced-display-flag 4:yes `
        BundledBinaryCompatibility.Ffmpeg.mkv
    if ($LASTEXITCODE -ne 0) { throw "mkvmerge failed with exit code $LASTEXITCODE." }
    Copy-Item -LiteralPath $fixture -Destination '.\BundledBinaryCompatibility.Mkvmerge.mkv' -Force
} finally {
    $temp.Delete($true)
}
```
