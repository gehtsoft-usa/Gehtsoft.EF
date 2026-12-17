# Gehtsoft.EF — Claude Code Project Notes

## SonarQube

- **URL:** http://192.168.1.25:9010
- **Project key:** EF (the project EntityFramework no longer exists on the server)
- **Token:** not kept in the repository; NG supplies it. For local tools it goes into the git-ignored `.sonar.config`.

Use the SonarQube Web API with `Authorization: Basic <base64(token:)>` (token as username, empty password) to read reports, issues, and coverage metrics. Analysis needs a project analysis token (`sqp_`); reading reports works with a user token (`squ_`).

## Editing rules

- **Never use `replace_all: true`** when extracting a string literal into a constant. Instead, first create the constant definition, then replace each usage individually or use a targeted `old_string` that includes surrounding context (e.g. the full statement) so the constant definition itself is never matched.
