# Copilot in Kenny

Start with [AGENTS.md](../AGENTS.md) and the binding
[Trust Contract](../docs/engineering/trust-contract.md). For `src/Kenny.Web/**`, apply the
[web instructions](instructions/web.instructions.md).

Run tests by the [test profiles](../docs/testing/verification.md#test-profiles): targeted tests while working,
`tools/test.sh essential` (plus `--also <Namespace>` for an area with extended tests) before finishing, and `tools/test.sh full`
only for a release or on request. Report the profile and its outcome, and never call an Essential pass comprehensive validation.

Keep Copilot's confirmation step: ask before each commit, push, pull request and merge,
even where the [general workflow](../docs/engineering/working-agreements.md#git) permits autonomous
`dev` work. Respect explicit owner preapproval for a specific action.

See [VS Code setup](../docs/development.md#vs-code).
