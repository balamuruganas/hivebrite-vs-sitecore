<#
    Generate Calendar Event Occurrences (Sitecore PowerShell Extensions)

    Runs CalendarOccurrenceSyncService.Sync() on demand instead of on item:saved.

    - Context item is a Calendar Event      -> syncs that one event.
    - Context item is a folder / Calendar   -> syncs every Calendar Event below it (asks first).

    Install as a Content Editor context-menu script:
      /sitecore/system/Modules/PowerShell/Script Library/<Your Module>/Content Editor/Context Menu/
          Generate Occurrences   (paste this script into the Script field)
#>

$eventItem = Get-Item -Path .   # context item (or: Get-Item -Path "master:/sitecore/content/.../Calendar Events/...")

if ($eventItem.Database.Name -ne "master") {
    Show-Alert "Run this on the master database."
    Close-Window
    return
}

$isEvent = [Feature.Event.Calendar.Services.CalendarEventReader]::IsCalendarEvent($eventItem)

if ($isEvent) {
    $events = @($eventItem)
}
else {
    # Plain tree walk (no Sitecore query, so Query.MaxItems does not cap the result).
    # Skips occurrence folders - nothing to find in there.
    $occurrenceFolderId = [Feature.Event.Calendar.CalendarTemplates+CalendarEventOccurrenceFolder]::TemplateId
    $events = New-Object System.Collections.Generic.List[Sitecore.Data.Items.Item]
    $stack = New-Object System.Collections.Generic.Stack[Sitecore.Data.Items.Item]
    $stack.Push($eventItem)
    while ($stack.Count -gt 0) {
        $current = $stack.Pop()
        if ($current.TemplateID -eq $occurrenceFolderId) { continue }
        if ([Feature.Event.Calendar.Services.CalendarEventReader]::IsCalendarEvent($current)) {
            if ($current.Versions.Count -gt 0) { $events.Add($current) }
            continue
        }
        foreach ($child in $current.Children) { $stack.Push($child) }
    }

    if ($events.Count -eq 0) {
        Show-Alert "No Calendar Events found below $($eventItem.Paths.FullPath)."
        Close-Window
        return
    }

    $answer = Show-Confirm "Generate occurrences for $($events.Count) Calendar Event(s) below '$($eventItem.Name)'?"
    if ($answer -ne "yes") { Close-Window; return }
}

$service = New-Object Feature.Event.Calendar.Services.CalendarOccurrenceSyncService
# Optional overrides:
# $service.HorizonDays     = 365
# $service.RecycleRemoved  = $true
# $service.RequireIsActive = $true

$results = foreach ($evt in $events) {
    try {
        # Sync(eventItem, occurrenceParent, now) - $null = defaults
        $r = $service.Sync($evt, $null, $null)
        [pscustomobject]@{
            Event     = $evt.Paths.FullPath
            Created   = $r.Created
            Updated   = $r.Updated
            Unchanged = $r.Unchanged
            Removed   = $r.Removed
            Error     = ""
        }
    }
    catch {
        Write-Log "[Calendar] Occurrence sync failed for $($evt.Paths.FullPath): $_" -Log Error
        [pscustomobject]@{
            Event = $evt.Paths.FullPath; Created = 0; Updated = 0; Unchanged = 0; Removed = 0
            Error = $_.Exception.Message
        }
    }
}

$results | Show-ListView -Title "Calendar occurrences" -InfoTitle "Generate occurrences" `
    -InfoDescription "Synced $($events.Count) Calendar Event(s)." `
    -Property Event, Created, Updated, Unchanged, Removed, Error
Close-Window
