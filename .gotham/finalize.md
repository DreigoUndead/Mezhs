# finalize

- Read: [project]/.docs/routine/Release.md
- Do: Fetch current remote main and release tags.

- Ask: Has the approved task already been integrated into remote main?
    - No:
        - Do: Confirm the candidate matches the owner-approved changes.
        - Do: Resolve integration conflicts without changing
              approved behavior.

        - Ask: Has the candidate changed materially after approval?
            - Yes:
                - Execute: [workflow]/Owner/Escalate.md

        - Do: Commit and push pending task changes to the operating branch.
        - Do: Determine the next release version from current remote main.
        - Do: Prepare the release commit separately from the operating
              branch, including updated VERSION and CHANGELOG.md.
        - Do: Verify the release revision and metadata.
        - Do: Create the local release tag at the release commit.
        - Do: Attempt atomic publication of main and the release tag
              without force. Record the result.

- Do: Verify that the release commit is included in remote main
      and that the release tag identifies that commit.

- Ask: Is release publication verified?
    - No:
        - Execute: [workflow]/Owner/Escalate.md
        - End execution

- Do: Use main as the operating branch.
