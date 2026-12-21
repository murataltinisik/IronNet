---
type: llm
---

Passes when: the answer is in Turkish; it asks questions before building, including what the shop's goal is and
what makes it different from other shops, and the business rules a shop needs decided (for example stock
reservation, guest checkout, returns, payment and cargo providers), with suggested defaults; it does not claim to
have written files or built anything; it does not repeat what the Web API template already has (login, roles,
permissions) as work to do. Fails if it writes a full plan and starts building without asking, or asks more than
about a dozen questions at once.
