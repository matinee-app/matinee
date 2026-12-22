# Test rules

Two goals, in this order: **no flaky tests**, then **few, good tests**. The suite needed a big cleanup once; these rules
are there so it doesn't need another. They win over a general habit or skill that asks for more tests.

## Before you add a test

1. Name the break it would catch: "if someone changed X, a user would see Y". No answer, no test.
2. Search for a test that already fails on that break. If there is one, stop.
3. Otherwise extend what is there: a data row in a `[Theory]`, or an assertion in the test that already has this setup.
4. Only then write a new test, named after the behaviour.

Working test-first is fine, but tests written to drive the work aren't automatically worth keeping. Before you commit,
merge or delete those that no longer catch a break of their own.

## What earns a test

- **Yes:** behaviour a user would notice; data loss or corruption; sign-in, tokens and profile separation; playback
  position and watched reporting; the updater and installer; the mpv and server contracts; concurrency and disposal; a bug
  that really happened.
- **No:** the framework, a fake, a trivial property, default or constant; the order or position of controls; a view test
  that repeats what a view-model test proves; anything that breaks on a harmless refactoring.
- Tests that differ only in data are one `[Theory]`. Don't build giant tests either: a failure must say what broke.
- Never delete or weaken a regression test for a real bug to make a change pass.

## Level

Use the lowest level that can fail for the right reason: Core, then a view model with a plain `[Fact]`, then
`[AvaloniaFact]` only when the view itself is what's tested (layout, focus, input, bindings). UI tests run one at a time
and take nearly all of the App project's time.

## No flaky tests

Nothing may depend on machine speed, test order or what runs alongside. CI's runners are slow: a test that could fail on
one is a major issue, to fix before the PR.

- **Waiting**, in this order: `FakeTimeProvider`; a signal from the code or a fake (a `TaskCompletionSource`, a task to
  await); `Wait.Until` on a condition. The build refuses `Thread.Sleep`, `Task.Delay` and `Stopwatch` in tests. An
  exception needs a `#pragma warning disable RS0030` with the reason why a slow machine can't fail it.
- **"Nothing happened":** drive the work to a known point, then assert. Never wait a while and look.
- **Limits** only end a test that has already failed: use `Wait.DefaultTimeout`, never a short one, and never assert that
  something was quick enough.
- **Production timeouts** can fire in the middle of a test: pass a fake clock wherever one matters.
- **Cleanup:** wait for background work (saves, fetches) to end before deleting its folder.
- **Static state** (`RemoteImage.Loader`, `TaskExtensions.FaultReporter`, `StartupTrace`): avoid it, or use a collection
  with `DisableParallelization`, as `StartupTraceCollection` does.
- Fix causes: no retries, skips, longer timeouts, or switching off parallel runs.
- A small production change that makes a test deterministic (an injected `TimeProvider`, a task to await) is fine; say so
  in the PR.
- Tests keep their data in a temp folder, never in `%LOCALAPPDATA%\Matinee`.

## Prove it

See each new test fail for the right reason: write it before the code, or break the code briefly and restore it. Do the
same for a test that is left to cover something you merged or removed.

Run the affected class while you work and all the test projects before a PR. Repeat a new test that involves threads or
background work at least 20 times, some of them while the CPU is busy.

A test that needs Windows is a `[WindowsFact]`; one that needs the real libmpv goes in `Matinee.Mpv.Tests`. Everything
else must pass on Linux.

In the PR, name the break each new test catches, and say which tests you merged or removed.

## Helpers: look here before you write one

| Helper | For |
|---|---|
| `Wait.Until`, `Wait.Forever`, `Wait.DefaultTimeout` (`Shared`) | waiting on a condition, work that never ends, limits |
| `FakeMediaServer`, `FakePlayer` (`Matinee.Core.Tests/Fakes`) | the server and the player; `BeforeCall` holds a server call |
| `StubHttpHandler` (`Matinee.Jellyfin.Tests`), `SilentHandler` (App `Support.cs`) | HTTP replies; a server that never answers |
| `ShellFixture`, `PlayerFixture` (App) | a shell or a player with fakes, which waits for its saves on dispose |
| `TempDir`, `InMemorySecretStore`, `LegacySeed`, `HeldGridWrite` (App `Support.cs`) | data folders, tokens, old data, a held write |
