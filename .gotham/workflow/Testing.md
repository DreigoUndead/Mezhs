# Testing

- Are you familiar with the contents of [taskDirectory]/changes.md?
    No -> Read [taskDirectory]/changes.md.

- Does the change affect application runtime behavior?
    Yes:
        - Read [projectDirectory]/.docs/routine/isolated-instance.md.
        - Read [projectDirectory]/.docs/routine/credentials.md when authentication is required.
        - Identify scenarios covering the acceptance criteria and affected existing functionality.
        - Start the application in the isolated test environment at the candidate revision.
        - Execute scenarios using real application components and integrations where applicable.
        - Verify actual provider message delivery when provider authentication or prompting is affected.
        - Record the tested revision, scenarios, observed results and untested areas.
        - Stop test processes and remove temporary resources without affecting the owner's running application.
    No:
        - Is the change limited to documentation or workflow instructions?
            Yes -> Verify affected links, procedure consistency and preservation of requirements.
            No -> Execute Escalate.md to resolve verification applicability.

- Is required verification unavailable or blocked?
    Yes -> Execute Escalate.md. Do not report PASS for unperformed verification.

- Are there problems?
    Yes:
        - Execute Debug.md.
        - Correct identified problems.
        - Execute AutomatedTests.md.

- Do corrections require further independent live verification?
    Yes:
        - Execute Changes.md.
        - Execute Handoff.md with Testing as the assigned role.

- Execute Changes.md.
- Execute RoleSwitch.md.
