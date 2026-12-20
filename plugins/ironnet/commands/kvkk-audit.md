---
description: Audits an IronNet solution for KVKK / GDPR: personal data fields, encryption, erasure, export, logs and retention
argument-hint: "[solution folder]"
---

Audit this IronNet solution for KVKK / GDPR, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/data.md`
(Personal data (KVKK / GDPR), Field encryption, Change history).

1. Find fields that hold personal data (names, e-mail, phone, TCKN, address, IBAN, birth date, IP, health or other
   special categories) in entities, DTOs, logs and exports. For each: is it marked `[PersonalData]`, is the owner
   `[DataSubject]`, is a sensitive one `[Encrypted]`, is it kept out of change history and logs (`[SensitiveData]`)?
2. `AddIronNetPersonalData`: are the export and erasure endpoints there and permissioned, does erasure cover every
   entity found (or `[EraseByDeleting]`), and are backups and search / vector indexes cleaned too?
3. Retention: logs, audit logs, deleted rows, uploaded files and exports: how long they stay and what removes them.
4. Consent and transfer: data sent to providers (SMS, mail, payment, AI models, cargo) and whether the privacy notice
   should name them.
Change nothing; report findings in order of risk, each with file:line and the fix, and fix only what the user then asks. This is a technical check, not legal advice: say so in the report.
