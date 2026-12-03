# MEŽS finalization

- Confirm the candidate matches the owner-approved changes.
- Read [projectDirectory]/.docs/routine/release.md.
- Check current main and resolve integration conflicts without changing approved behavior.
- Has the candidate changed materially after approval?
    Yes -> Execute workflow/Escalate.md before integration.
- Commit and push pending task changes to the operating branch.
- Determine the next release version from current main.
- Integrate the approved changes into main and update VERSION and CHANGELOG.md as one release, following the release procedure.
- Verify the integrated revision and release metadata.
- Create the v<version> tag at the finalized release commit.
- Is finalization incomplete?
    Yes -> Execute workflow/Escalate.md. Record the actual state and do not claim a completed release.
- Set main as the operating branch.
