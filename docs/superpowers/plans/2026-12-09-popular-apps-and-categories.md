# Plan: popular apps view and categories for added apps

1. `Categories.Guess` (Data.cs) with keyword rules; `ListFile.AddPackage(source, id, name, category)` files into the group; `SetupRecipe.AddWingetApp` does the same. Search add and "apps found on this PC" pass a guess.
2. `PopularApps` key list, `AppItem.IsPopular`, `AppGroup` trim state (`Expanded`, `MoreText`, `MoreVisibility`).
3. `MainUi.Apps`: "popular" filter (default) in the rail; `ApplyFilter` trims; the `group-more` header link; search remembers and restores the view.
4. Tests in CoreTests, UiTests and E2eTests; README and technical reference; screenshots.
