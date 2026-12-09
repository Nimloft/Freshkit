# Popular apps view and categories for added apps

## Problem
The Apps page lists all 271 catalog apps at once, which is too much for a first look. Apps added from **Add apps** (and from this PC or Copy this PC) always landed under "Other".

## Decision
The user chose option C of three mock-ups: keep today's categorised checklist, but trim each category to its popular apps, with a "Show N more" link in the header.

- A new **Popular apps** entry is first in the view picker and is the default. Each category shows its popular apps (a curated list of about 42, three or four per category) plus every ticked app. Every category stays visible, even when none of its apps are popular.
- **Show N more** / **Show fewer** expands one category for the session.
- **All apps**, a category, **Selected** and searches show everything that matches. Clearing a search returns to the earlier view.
- Added apps get a category from `Categories.Guess`: the known-ID map, then the name with spaces removed, then keyword rules on the name and description. They are written at the end of that category's `::GROUP` in their section. If the section has no such group, a new group is started. Apps with no match stay ungrouped (Other).

## Tests
- Core: guesses for browser, video editor, code editor and unknown apps; lines go under the right group for search and for Copy this PC.
- UI: every popular key exists in the catalog; the popular view trims, Show more expands one category, and search and clear switch views.
- E2E: clicks the Show more link and the default view.
