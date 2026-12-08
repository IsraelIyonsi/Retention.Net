# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - Unreleased

### Added

- Fluent retention declaration (`RetentionModelBuilder`): anchor member, window, then delete or anonymize-and-keep-row, with statute citations.
- Fail-closed soundness analysis over the EF model (six gap kinds), with delete ordering conflicts surfaced in the plan.
- `IRetentionSweeper`: pure dry-run `PlanAsync` (estimated and held row counts), `ExecuteAsync` gated by `ExecuteOptions.Confirm`.
- Keyset-paged batches, one transaction per batch, a global `MaxBatches` budget, FK child-first delete order.
- Scrubs: `AnonymizeNull` and `Redact` (set-based), `Mask` and `Hash` (per row); marker-driven idempotency, never ciphertext-shape driven.
- `IRetentionLegalHold` (fail closed), `ISweepLock`, `IRetentionEvidenceSink`, `StatuteCatalog` (NDPA and GAID values are DRAFT).
- `Retention.Net.AuditChain` and `Retention.Net.Hosting` (`AddRetentionBackgroundService`).
- The foreign-key topological sorter is a verbatim copy of the SubjectRights.Net sorter (namespace changed).

### Known v1 gaps (0.2 fast-follows)

- Scrub-level `StatuteCitation` is a resolved-model field with no fluent builder entry point; rule-level `.Citing()` works.
- `RuleSweepSummary.RowsAffected` counts committed `sweepKeys.Count`, not the provider's ExecuteDelete/ExecuteUpdate return value; equal under current assumptions. Consider asserting the provider count as defense-in-depth.
