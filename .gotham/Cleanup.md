# Cleanup

- Ask: Did the calling procedure create a temporary instance?
    - Yes:
        - Do: Run [project]/.gotham/scripts/instance-cleanup.ps1
              with the instance identifier returned by the startup script.
