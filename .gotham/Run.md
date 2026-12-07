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

- Return: Running instance.
