---
tags: [troubleshooting, turkish]
runs: 2
max_turns: 10
allowed_tools: [Read, Glob, Grep, Skill]
---

IronNet projeme yeni bir `Invoices` feature'ı ekledim, `[RequirePermission("Invoices.View")]` var.
Admin dahil herkes 403 alıyor. Neden olabilir?
