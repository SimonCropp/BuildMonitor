record SummaryDto(
    int Connections,
    int Pipelines,
    int Failing,
    int Running,
    string TrayIcon,
    string Status,
    IReadOnlyList<ConnectionDto> ConnectionHealth,
    // Failures the user put off, which Failing leaves out as the tray does.
    int Deferred = 0);
