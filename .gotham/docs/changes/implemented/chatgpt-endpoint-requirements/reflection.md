# Reflection

The first isolated run removed its database before the runner recorded the preparation failure reason. That left only the exception type and required a second authorized run. The second run read the terminal records and saved sanitized evidence before removing the clone.

For future isolated diagnostic tests, verify that the collector saves the required terminal fields before releasing the test copy. Use the same rule for successful and failed turns.
