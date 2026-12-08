# Retention.NET

Declarative data retention sweeps for EF Core: delete or anonymize expired rows on a schedule, with a dry-run plan, legal-hold seam, and a PII-free receipt. Targets net8.0 and net10.0.

Not legal advice. Retention periods and statute citations are yours to confirm with counsel; NDPA and GAID catalog values are DRAFT.

## Usage

```csharp
services.AddRetention<AppDbContext>(b =>
    b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(RetentionWindows.Days(90))
        .ThenAnonymize(x => x.CustomerEmail, RetentionStrategy.Hash).KeepRow());

var plan = await sweeper.PlanAsync();
var receipt = await sweeper.ExecuteAsync(plan, new ExecuteOptions { Confirm = true });
```

## Limits (v1)

- Supported key types: single-column int, long, string, Guid.
- Database-level cascades are not modelled: a cascading delete can remove rows outside a rule; an optional inbound FK produces a warning.
- Planning with a real legal hold reads every candidate key.
- Mask and Hash are pseudonymization, not anonymization; the receipt flags them.

## Out of scope

Backups, replicas, logs, search indexes, caches and any data outside the EF context are not touched. Subject-level requests belong to SubjectRights.Net.

## Comparison

Unlike generic purge jobs or row-expiry libraries, Retention.NET refuses unsound models at startup, plans before it acts, and resumes safely after partial sweeps.
