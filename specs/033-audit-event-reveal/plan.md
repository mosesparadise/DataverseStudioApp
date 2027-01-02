# 033 · Implementation plan

1. Test and extend the desktop and Electron contracts with `revealAll` scoped to the current search and selected event. The request has no field list, raw values or caller-provided authorization.
2. Derive eligible fields from the current masked detail. Honor the effective reveal policy and native confirmation. Perform a new authorized read and project a temporary inspector result. Keep the existing safe representation for all other consumers.
3. Add a single action in the shared inspector, a visible disclosure indicator and immediate remasking. Exercise cancellation and a late response under Privacy mode.
4. Build all three hosts from one renderer, run the release checks and test against the same authorized data. Keep user-controlled approval separate from accessibility inspection.
5. Verify the public feature branch's build, tests, scans and downloadable packages at the pushed revision. Leave deployment and the default feature flag unchanged.
