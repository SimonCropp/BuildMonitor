# Connections

The CI services being watched. Connections, at the bottom of the window or in the tray menu, opens the list.

Windows:

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.Connections.verified.png">

Each connection shows its service and how its last poll went. Click one to edit it, or Add connection for a new one. See [Authentication](auth.md) for what each provider needs.

Each editor saves its own connection, so the list has Back rather than Save and Cancel, and closing an editor opened from it comes back to it. Until there is a connection, Add connection is also at the bottom of the window itself.

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.ConnectionNew.verified.png">

Test checks the credential without saving. Sign in starts a browser or device sign in where the provider supports one. Save stores the credential in the platform's secret store and starts polling; nothing secret is written to settings.json. Where the store refuses it, as a locked keyring does, the editor stays open and says why, with nothing saved. Saving a connection with another server, scope or user finds its pipelines again on the next poll.

Where the provider reports what a credential may do, Test says so, and a connection whose credential can only watch shows as watch only in the list. Its rows offer no Retry, Cancel or Run next. Each provider's page says what it checks.

A GitHub connection that an organization has not granted access says so in the list, naming the organization. See [builds missing from an organization](troubleshooting.md#builds-are-missing-from-a-github-organization).

Remove, on a connection already saved, first opens a page naming it and saying what removing it deletes. Only that page's Remove deletes anything.
