# Research

- Ask: Are the research questions established?
    - No:
        - Execute: [workflow]/Owner/GrillMe.md

- Do: Identify information sources relevant to the request.

- Ask: Does the research require a running application instance?
    - Yes:
        - Execute: [project]/.gotham/Run.md

- Do: Investigate the research questions.
- Do: Evaluate the reliability of the evidence.

- Execute: [project]/.gotham/Cleanup.md

- Ask: Was the answer found in project documentation?
    - No:
        - Read: [workflow]/Documents/Guidelines.md
        - Ask: Should this information be present in project documentation?
            - Yes:
                - Ask: Is Research executed as part of a change task?
                    - Yes:
                        - Do: Update or create the relevant documentation.
                    - No:
                        - Do: Include recommended documentation changes in the findings.

- Return: Findings, supporting evidence and uncertainties.
