# Stashwire

**Powered by bagheeralabs**

Stashwire organizes loose files on your Desktop or in any folder you choose. Sort by category, extension, or filename rules, then preview the proposed moves before applying them.

[Download Stashwire for Windows x64](https://github.com/Advaita-expo/stashwire/releases/latest/download/Stashwire-Windows-x64.zip)

![Stashwire's dark neon organizer with a file preview and destination folder summary](docs/images/organize.png)

## Get started

1. On 64-bit Windows, install the x64 .NET 10 Desktop Runtime if you need it. [Microsoft .NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
2. Extract the Windows ZIP and open `Stashwire.exe` from the extracted folder. Keep the extracted files together.
3. Use your Desktop or choose another folder with **Browse**. Select a sorting method and click **Preview files**.
4. Select the files you want to move and click **Organize**. Stashwire adds a numbered suffix when a destination name is already taken.

If **Add to Start menu** is available in the sidebar, choose it to make the app searchable in Windows. The shortcut points to the folder you opened the app from. Run the action again after moving the app to a new folder.

Stashwire scans the top level of the chosen folder. It skips existing subfolders, shortcuts, filesystem links, and hidden and system files.

## Sorting methods

- **Category** groups common formats into folders such as Documents, Images, and Spreadsheets.
- **Extension** groups files into folders such as PDF, JPG, and ZIP.
- **Filename** uses your rules to match a full filename or text anywhere in it, at the beginning, or at the end. Stashwire applies the first matching rule.

![Filename rules screen showing five examples that route matching files to custom folders](docs/images/filename-rules.png)

## Activity and undo

Open **Activity** to inspect a run and see each file's destination and result. **Undo this run** restores files when their original paths are available and the moved files still match their recorded metadata. Empty destination folders remain after undo.

![Activity screen with a completed run, file results, and the Undo this run button](docs/images/activity.png)

Rules and run history are stored locally in `%LOCALAPPDATA%\DeskSort`.

## Build from source

Use the .NET 10 SDK on Windows. Run this from the repository folder to publish the app.

```powershell
dotnet publish -c Release --self-contained false -o bin/Stashwire
```
