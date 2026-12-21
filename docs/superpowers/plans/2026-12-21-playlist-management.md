# Playlist Management Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove, reorder, rename and delete in playlists, over one shared drag-to-reorder list.

**Architecture:** `ReorderList` (an ItemsControl whose containers draw grip and mark) talks to an `IReorderSource`.
Playlist edits go through `IMediaServer`; the page applies them at once, queues the calls and rolls back on failure.

**Tech Stack:** .NET, Avalonia 12, CommunityToolkit.Mvvm, xunit with Avalonia.Headless.

**Spec:** docs/superpowers/specs/2026-12-21-playlist-management-design.md

## Global Constraints

- One drag-reorder implementation; no per-row arrow buttons. Jellyfin 10.10 or newer.
- No `*-deferred.md` notes. PR title `feat(playlists): …`.

## Review Focus

- A long list scrolled to the middle: a drop lands in the gap under the pointer, not at the end (Task 1).
- A playlist with music between videos: a move lands after the row shown above it (Task 2).
- Two quick edits, the first refused: both go back (Task 3).
- F5 while an edit is under way: the edit isn't undone on screen by the older list (Task 3).
- Deleting is refused with 401: a notice, not a sign-out (Task 2).

### Task 1: ReorderList, and Home on it

**Files:** create `src/Matinee.App/Controls/{IReorderSource,ReorderList,ReorderRow}.cs`, `Theme/ReorderList.axaml`,
`tests/Matinee.App.Tests/ReorderListTests.cs`; modify `App.axaml`, `HomeLayoutSettings.cs`, `SettingsView.axaml(.cs)` and
Home's tests; delete `HomeRowDrag.cs`.

**Interfaces:** `IReorderSource { string KeyOf(object row); bool MoveTo(object row, int index); }` (index = final
place; false = nothing moved). `ReorderList : ItemsControl { IReorderSource? Source; IDataTransfer DataFor(object row) }`.
`ReorderRow : ContentControl` with pseudo-classes `:movable`, `:dropabove`, `:dropbelow`.

- [ ] Tests over a plain and a virtualized scrolled list: drop in a lower half goes after; drop at the end; own gap moves
  nothing; mark shows one gap and clears on leave and drop; foreign data ignored; Alt+↑/↓ keeps focus on the row; plain
  arrows don't move; null Source has no grip and ignores all; edge drag scrolls. Run, see them fail, implement, pass.
- [ ] Move Home over, delete `HomeRowDrag`, keep Home's view tests green. Commit.

### Task 2: Server calls

**Files:** `IMediaServer.cs`, `Models/PlaylistEntry.cs`, `MediaItem.cs`, `JellyfinServer.cs`, Dto, `ItemMapper.cs`, fake server, tests.

**Interfaces:** `record PlaylistEntry(string Id, MediaItem Item)`; `GetPlaylistItemsAsync` returns entries;
`RemoveFromPlaylistAsync(playlistId, entryId, ct)`; `MoveInPlaylistAsync(playlistId, entryId, string? afterEntryId, ct)`
(null = first); `RenamePlaylistAsync(id, name, ct)`; `DeletePlaylistAsync(id, ct)`; `CanEditPlaylistAsync(id, ct)`;
`MediaItem.CanDelete`.

- [ ] Tests against a small simulated server with 10.11's and 10.10.7's move rules: every (from, to) pair for 1–5 entries
  ends in the wanted order. Request shapes for the rest. 401 on delete with a live session becomes 403. Implement. Commit.

### Task 3: Page edits, undo, rename, delete

**Files:** `PlaylistViewModel.cs`, `PlaylistRowViewModel.cs`, `PlaylistActions.cs`, `PlaylistView.axaml`, `PosterCard`,
`MediaCardViewModel.cs`, `ShellViewModel.cs`, `ShellContext.cs`, `RootViewModel.cs`, `ConfirmDialogViewModel.cs`, `MainWindow.axaml`.

**Interfaces:** `ShowNotice(string, string actionLabel, Action)`; `PromptAsync(title, placeholder, confirm, initial = "")`;
`PlaylistActions.{CanEditAsync, RenameAsync, DeleteAsync, Changed}`; `GetPlaylistsAsync` returns editable ones only.

- [ ] Tests: optimistic move then rollback; ordered calls; dropped queue; remove, undo; undo after neighbour gone; read-only page;
  rename updates title; delete confirms, goes back, clears the menu; menu leaves out read-only. Implement. Commit.

### Task 4: Verify and PR

- [ ] `dotnet test`; whole-branch review by a fresh reviewer; dev-build check; PR.
