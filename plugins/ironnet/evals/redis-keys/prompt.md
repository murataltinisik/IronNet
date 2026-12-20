---
tags: [redis, turkish]
runs: 2
max_turns: 8
allowed_tools: [Read, Glob, Grep, Skill]
---

IronNet Redis'te `ironnet:user-sessions:...` ve `RefreshToken:...` anahtarlarını görüyorum. Bunlar
ne işe yarıyor? Önbellek bozuldu gibi, production'da FLUSHDB yapsam olur mu?
