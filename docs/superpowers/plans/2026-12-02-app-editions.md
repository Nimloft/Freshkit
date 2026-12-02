# App edition implementation

1. Verify public WinGet and Chocolatey package IDs for the editions and confirm installer and licensing details with the publishers.
2. Add the edition families to the existing package variant model. Set the embedded Voicemeeter entry to Standard and reuse the existing publisher icon.
3. Display the selected edition in the app library, installation options, and setup review. Use its package ID for version lookups and preserve that ID in recipes and snapshots.
4. Cover default selections, an edition switch, an older Potato recipe, and installed-edition verification in the existing test runners. Run the catalog check, full suite, rendered UI checks, and portable preview.
