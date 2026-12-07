# Testing

- Ask: Is live application testing applicable to this project?
    - No:
        - Execute: [workflow]/Owner/Escalate.md

- Ask: Is live application testing applicable after any escalation?
    - Yes:
        - Do: Identify scenarios covering the acceptance criteria and affected existing functionality.
        - Execute: [project]/.gotham/Run.md
        - Do: Execute the scenarios using the running application.

        - Ask: Are there problems?
            - Yes:
                - Execute: [workflow]/Analysis/Debug.md
                - Do: Correct the identified problems.
                - Execute: [workflow]/Analysis/AutomatedTests.md

        - Execute: [project]/.gotham/Cleanup.md

        - Ask: Were any corrections made or decisions accepted?
            - Yes:
                - Execute: [workflow]/Documents/Changes.md

        - Ask: Do the corrections require further live verification?
            - Yes:
                - Execute: [workflow]/Repository/Commit.md
                - Execute: [workflow]/Execution/Handoff.md with Testing as the assigned role.
    - No:
        - Do: Require explicit owner approval before omitting live application testing.

- Execute: [workflow]/Execution/RoleSwitch.md
