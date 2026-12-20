---
tags: [language]
runs: 2
max_turns: 8
allowed_tools: [Read, Glob, Grep, Skill]
---

In my IronNet API the validator message shows "Verification code must be {0} characters long."
literally. The rule is `.Length(6).WithMessage(localizationService.Translate("Validations.Code.InvalidLength"))`.
Why, and what is the fix?
