# Kenny

Follow [AGENTS.md](../AGENTS.md): it holds the working rules, the development loop, the project layout and the coding conventions. Read [docs/design.md](../docs/design.md) before changing behaviour; it records the owner's decisions.

Kenny is a private scanning and document-intelligence app (eSCL, OCR, Mistral). Ask before every commit, push, pull request and merge; the repository is on GitHub (`gh`), with the owner's Forgejo as the backup remote `local-backup`. Every major development step starts with an issue, continues on a branch linked to it (`gh issue develop`) and ends with a pull request, as described in the Git section of AGENTS.md. Keep credentials, real documents, OCR text and model replies out of Git, tests and the conversation; test with synthetic data and the fake scanner. No paid requests beyond the standing go-ahead in AGENTS.md.
