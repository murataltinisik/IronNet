---
description: Sets up file storage (local, S3 or Azure Blob) with upload checks and a working upload in an IronNet API
argument-hint: "<local|s3|azure> [Entity for the example upload]"
---

Set up file storage `$ARGUMENTS`, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/files.md` (Cloud storage, Upload checks) and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/upload.md` first and use only the registration methods and options it shows. When the solution is not in the working folder, write every file (path and code) in the answer instead, in the template's shape.

1. Registration for the chosen provider; bucket or container, region and keys in `.env` (placeholders in
   `env.example.txt`). Files are private by default; links are signed and short-lived.
2. Upload checks: size limit, allowed types by content (not only the extension), image limits, and file names that
   never come from the user as a path.
3. When an entity is named, add the upload command and the download query as `upload.md` shows, with permissions,
   the file key stored on the entity, and deletion of the stored file when the record is removed for good.
4. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report. Say how to test it locally (local provider, or MinIO / Azurite for S3 / Azure).
