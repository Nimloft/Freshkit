# Workspace polish implementation

1. Restyle both themes and size backup profiles for dense browsing.
2. Reuse the settings engine's installed-app inventory and require repository evidence for the built-in GitHub profiles.
3. Keep starter profiles in place until dismissal, independently of app selection.
4. Parse nested Chocolatey metadata and use the package gallery or exact CLI search as fallbacks. Add a winget version table fallback and fetch GitHub tags without requesting assets.
5. Test selection geometry, installed-only backup filtering, and version parsing. Render both themes and verify the portable build.
