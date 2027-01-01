# Definition of done

Apply the checks that fit the change. A link repair needs a working destination and a clean diff,
not a scanner run. For a migration, check the upgrade path and preservation of existing data.

- [ ] The change meets the request or issue criteria. The diff is focused and preserves unrelated work.
- [ ] No [Trust Contract](trust-contract.md) guarantee is weakened. For a significant change, the affected guarantees and the
      evidence are recorded in the issue or pull request, with anything that remains unproven.
- [ ] For code, `dotnet build` finishes without warnings, `dotnet format --verify-no-changes` is clean,
      the [affected tests](../testing/verification.md) and the Essential [test profile](../testing/verification.md#test-profiles)
      (`tools/test.sh essential`, plus `--also <Namespace>` for a subsystem with extended tests) pass. A bug fix has a regression
      test that fails without it. Report the profile that ran with its outcome, and skipped checks and missing prerequisites explicitly.
      Essential is not comprehensive validation; the Full profile gates a release.
- [ ] An interactive page keeps what prerendering showed when the circuit starts: load the first view in
      `LoadInitialAsync` (before the first render) or hand the state over, and never swap in a spinner or empty form.
      Check new or changed pages with `tools/stability-probe`.
- [ ] Relevant failure, retry and access paths have been checked. Upgrades preserve saved settings,
      including spending limits, scanners and tags. Check the [data boundary](../security/access-and-data.md)
      and the diff for private material, unintended provider calls and secrets.
- [ ] A change that adds, changes or removes persistent user data has been checked for its effect on export completeness,
      restore correctness and [archive compatibility](../portable-archive.md#changing-the-format). Existing archive
      fixtures are unchanged.
- [ ] The [authoritative docs](working-agreements.md#documentation-and-evidence) reflect what changed.
      Check affected links, examples and agent instructions.
- [ ] A change to a user-facing screen, workflow, setting or label has been checked against the
      [help topics](../help.md). Update the affected topics (English and German), add a topic only when it
      is justified, and keep page mappings valid. `dotnet test` includes the help content check.
- [ ] Review the actual diff, address feedback and record what was verified and what was not.
      Follow the applicable [branch and approval rules](working-agreements.md#git) before publishing.
