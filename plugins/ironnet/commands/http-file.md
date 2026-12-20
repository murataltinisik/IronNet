---
description: Writes a .http file (or a Postman collection) with authenticated requests for an IronNet feature
argument-hint: "[feature or controller; default: all] [postman]"
---

Write requests for `$ARGUMENTS`, using the `ironnet` skill.

1. Read the controllers: routes, methods, route and query parameters (`page`, `size`, `filter`, `sort`), bodies and
   which actions need a token. Read `launchSettings.json` for the local address.
2. Write `<Ns>.http` next to the API project (VS Code REST Client / Rider / Visual Studio format): variables for the base
   URL and the token, a sign-in request that stores the token (the template's auth route), then one request per action
   with a realistic body and a filter example on lists. With `postman` in the arguments, write a Postman v2.1
   collection instead, with the same requests and a pre-request token.
3. Credentials come from variables or the environment (`{{email}}`, `{{password}}`); never write the seed admin's real
   password or any secret into the file.
