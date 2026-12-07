# Run

Verification of a candidate revision requires running that revision.

- Ask: Is the current execution running through MEŽS?
    - Yes:
        - Ask: Does the task require modified code or isolated
               application state?
            - No:
                - Return: Current MEŽS instance.

- Do: Run [project]/.gotham/scripts/instance-start.ps1
      with the operating branch name.

- While: The returned instance state is Starting.
    - Do: Run [project]/.gotham/scripts/instance-start.ps1
          with -InstanceId and the returned instance identifier.

- Ask: Is the returned instance state Ready?
    - No:
        - Do: Inspect the reported startup evidence.
        - Do: Run [project]/.gotham/scripts/instance-cleanup.ps1
              with the returned instance identifier.
        - Execute: [workflow]/Owner/Escalate.md
        - End execution

- Return: Running instance.
