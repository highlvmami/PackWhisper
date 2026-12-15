# Silent install

The setup wizard can also run without a window. This is for scripts, managed deployments and winget. In this mode it asks nothing; the result is reported by the exit code and the log file.

```powershell
PackWhisper-Setup.exe /S --accept-license
```

In the wizard the license (MIT) is accepted with a check box; in a silent install give that consent with `--accept-license`. It is not needed when an existing installation is updated.

## Options

| Option | Meaning |
| --- | --- |
| `/S`, `/SILENT`, `/VERYSILENT`, `--silent`, `--quiet` | Run without a window. |
| `--accept-license` | Accept the license (required for a new install). |
| `--dir <folder>` or `/DIR=<folder>` | Install folder. Default: `AppData\Local\Programs\PackWhisper` of the current user. |
| `--all-users` | Install for all users. Needs an elevated (administrator) process. |
| `--components a,b` | Only the given components (required ones are always added). Without it the recommended set is installed. |
| `--full` | Install every component. |
| `--no-desktop-shortcut`, `--no-start-menu`, `--no-associations` | Skip the desktop shortcut, the Start menu shortcut or the file associations. |
| `--add-to-path` | Add the `pwhisper` command line tool to PATH. |
| `--launch` | Start the app after the install. |
| `--lang tr` or `--lang en` | Language of the log. |
| `--offline <folder>` | Folder of the full package, for installs without internet. |
| `--uninstall` | Remove. `--delete-data` also deletes user data. |

## Exit codes

| Code | Meaning |
| --- | --- |
| 0 | Success |
| 1 | The install failed (details in the log) |
| 2 | Release information could not be fetched (no internet) |
| 3 | The license was not accepted |
| 4 | Unknown option |
| 5 | Administrator rights are needed |
| 6 | Nothing is installed to remove |

## Npcap

A silent install neither installs nor downloads Npcap. Live capture needs Npcap installed separately; opening files, analysis and the laboratory work without it. That is why the normal wizard asks for Npcap in a separate step with an explicit confirmation.

## Note

This mode has not been tried with a real install on a Windows machine; reading the options is covered by unit tests and the build by CI. If something goes wrong, share the log file (the PackWhisper log under `%TEMP%`) in an issue.
