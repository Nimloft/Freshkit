# Close and back up implementation

1. Add the action to the manual Backup panel. Reuse ZIP selection and require confirmation before sending close requests.
2. Match the selected built-in profiles against live process names. Request a normal window close for matching processes owned by the current user and wait for them to exit on the existing backup worker thread.
3. Use the existing backup engine and skipped-profile reporting. Test profile selection, the graceful-close path, and the new control at both window sizes. Build and verify the portable EXE.
