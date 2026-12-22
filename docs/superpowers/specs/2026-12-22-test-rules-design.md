# Test rules for agents: design

Approved by the owner on 2026-12-22.

## Intent

The suite grew to about 2,000 test methods in five weeks and then needed seven PRs (#139, #140, #142–#146) to remove
flaky and low-value tests. An agent starting fresh should write tests the owner would keep, so that no second cleanup is
needed.

## Approaches

1. Written rules only: quick, but an agent can miss them.
2. **Chosen:** written rules, plus a build that refuses real-time waits in tests. The build catches the mechanical part,
   the rules cover what needs judgement.
3. Also a test limit, or an automatic review on every PR: a limit rewards cramming checks into giant tests, and a review
   costs usage on every PR.

## Design

- `CLAUDE.md` at the root, which every session reads, sends agents to the test rules before they plan, write or review
  tests. Plans list the behaviours to prove, not test code: ready-made test code in plans is where many tests came from.
- `tests/CLAUDE.md` holds the rules, about a page. `CONTRIBUTING.md` links to it.
- `Microsoft.CodeAnalysis.BannedApiAnalyzers` runs in the test projects only, with `tests/BannedSymbols.txt`:
  `Thread.Sleep`, `Task.Delay` on the real clock, and `Stopwatch`. Warnings are errors, so each fails the build, and the
  message says what to use. A valid use needs a `#pragma` with its reason.
- `Wait.Forever` replaces the valid infinite `Task.Delay`.
- The PR template asks which break each new test catches.

## Not covered

The build can't judge a test's value, and it doesn't see every timing mistake (a short `WaitAsync` limit, or the real
`TimeProvider` where a timeout matters). Those stay with the rules and the review.
