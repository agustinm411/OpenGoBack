# OpenGoBack manual

Version 0.1.0, December 2026.

OpenGoBack saves restore points of your folders and lets you go back to them. Use it to undo changes, recover deleted files or return the computer to a working state.

**Important:** points are stored on the same computer. If the disk fails, they are lost. OpenGoBack does not replace a backup on another disk.

## First steps

1. Open OpenGoBack. On Windows it asks for administrator rights. On Linux it manages only your files, unless you choose **Manage the whole computer** in the **File** menu.
2. On the **Settings** tab, review **Protected folders**. Use **Add folder** or **Protect the whole computer**.
3. Press **Save settings**.
4. Press Ctrl+N, type a description if you want, and accept.

The first point takes longer because it stores everything. Later points store only what changed.

## Create points automatically

In **Settings**, choose an option in **Create points automatically**: **Never**, **At regular intervals** or **Every day**. If nothing changed, no point is created.

A service does this. The **Restore points** tab says whether automatic protection is on.

- Windows and Linux (whole computer): the installer turns the service on. It starts creating points once you save the settings for the first time.
- Linux, only your files: turn it on once with this command:

```bash
systemctl --user enable --now opengoback
```

## Go back to a point

1. In **Restore points**, select a point.
2. Press **Go back to this point**.
3. Review the list of changes. Nothing has been modified yet.
4. Clear **Delete anything created after that point** to keep new files.
5. Press **Restore now**.

If you leave **Create a safety point first** checked, you can undo the restore by going back to that point.

## Restore the system on restart

This is the recommended way when the point includes system files. The restore happens before the system loads, with no files in use.

1. Only once: **Tools** menu, **Install boot recovery**.
2. Select the point and press **Go back to this point**.
3. Press **Restore on restart**.
4. Restart. The restore starts by itself and then the computer restarts again.

To change your mind before restarting: **Tools**, **Cancel restore on restart**.

### If the system does not start

Choose **OpenGoBack** in the boot menu. A numbered list of points appears. Type the number, press Enter and confirm by typing YES.

**Accessibility:** that environment is text only and has no screen reader. While the computer still works, use **Restore on restart**, which needs no reading or typing during startup.

### Requirements

- Linux: Debian, Ubuntu or derivatives, with GRUB and initramfs-tools.
- Windows: experimental, not tested on a real computer. It does not install if BitLocker protects the system drive. Try it first on a computer without important data.

## Recover individual files

1. In **Restore points**, select a point and press **Browse files**.
2. Move through folders with Enter and go back with Backspace, or type in **Search by name**.
3. Select one or more items.
4. Press **Restore in place** or **Restore to another folder**.

**View versions** shows every stored version of a file.

## Review changes

The **Change log** tab lists files created, modified, renamed and deleted while the service is running. In **Show** you can also choose OpenGoBack activity.

**Compare with previous**, in **Restore points**, shows the differences between two points.

## Control disk space

- **Points to keep**, **Days to keep** and **Maximum space in MB** limit what is stored. They apply after each automatic capture.
- A protected point is never deleted automatically. To protect it, press **Edit** and check **Protect**.
- The latest point is always kept.
- If less than 5% of the disk is free, no new points are created.

## Exclude files

In **Exclusions**, type one per line:

- A full path excludes that folder and everything in it. `*` is allowed, for example `/home/*/Downloads`.
- A name without a path excludes everything with that name, for example `node_modules` or `*.iso`.

Excluded items are neither stored nor deleted when restoring.

## Keyboard

| Key | Action |
|---|---|
| Ctrl+N | Create point |
| F5 | Refresh |
| F1 | Open this manual |
| Ctrl+Page Up and Ctrl+Page Down (Linux), Ctrl+Tab (Windows) | Switch tabs |
| Enter | In points, browse files. In files, open the folder or view versions |
| Backspace | In files, go up one level |
| Delete | In points, delete |
| Escape | Close a window or cancel an operation |

Buttons have access keys: Alt plus the underlined letter.

On Linux, Orca needs the `libatk-wrapper-java` package. The installer recommends it.

## Command line

`opengoback help` lists every command. For example, see what would change and then restore a folder:

```bash
opengoback plan 3 ~/Documents
```

```bash
opengoback restore 3 ~/Documents --yes
```

With `sudo`, or as administrator on Windows, the points of the whole computer are used.

## Common problems

**Some files could not be read.** When the point is created you are told which ones and why. They keep their last stored version. A full restore does not replace them if they exist on disk.

**Some files were not restored on Windows.** If they were in use, they are replaced on restart.

**The stored data is damaged.** Use **Tools**, **Verify stored data**. If there is damage, create a new point to store again what still exists.

**I uninstalled OpenGoBack and space is missing.** Points are not deleted when uninstalling. They are in `/var/lib/opengoback`, `~/.local/share/opengoback` or `C:\ProgramData\OpenGoBack`.

## Privacy

Points include unencrypted copies of your files, in a folder that only the administrator or your user can open. OpenGoBack does not send data anywhere.

## Help

Report problems at <https://github.com/agustinm411/OpenGoBack/issues>.
