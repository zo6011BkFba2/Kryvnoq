using System.Collections.Generic;

namespace CapstoneFrontend.Models;

public static class ExerciseCatalog
{
    public static IReadOnlyList<ExerciseDefinition> All { get; } =
    [
        new(
            "A01",
            "A01: Review access control",
            "Beginner",
            "A user can open another user's record by changing an identifier in a request.",
            "What is the most important control to verify?",
            [
                "The server checks the current user's permission for the requested record.",
                "The identifier is difficult to guess.",
                "The page hides the record link from the user."
            ],
            0,
            "A client-side change must not grant access by itself.",
            "Authorization must be checked on the server for each protected resource and action."),
        new(
            "A02",
            "A02: Harden configuration",
            "Beginner",
            "A deployment includes sample accounts and services that the application does not use.",
            "What is the safest next step?",
            [
                "Disable unused features and remove sample accounts before deployment.",
                "Leave them enabled in case they are useful later.",
                "Rely on users not discovering them."
            ],
            0,
            "Reduce the number of enabled features and accounts to what is required.",
            "Secure configuration removes defaults and functionality that the deployed application does not need."),
        new(
            "A03",
            "A03: Manage dependencies",
            "Intermediate",
            "A team is adding a third-party package to a production application.",
            "Which process best reduces supply-chain risk?",
            [
                "Use a trusted source, record the version, and review updates and advisories.",
                "Always install the newest package without reviewing changes.",
                "Copy package files from an unknown download site."
            ],
            0,
            "Know where the package came from and which version is being built.",
            "Trusted sources, controlled versions, and reviewed updates help teams manage dependency risk."),
        new(
            "A04",
            "A04: Protect sensitive data",
            "Intermediate",
            "An application encrypts stored customer data.",
            "Where should the encryption key be kept?",
            [
                "In a protected key store with access limited to the application that needs it.",
                "In the same public repository as the application code.",
                "Inside each record next to the encrypted data."
            ],
            0,
            "Protecting encrypted data also requires protecting the key separately.",
            "Keys should be managed separately from the data they protect, with restricted access and rotation when needed."),
        new(
            "A05",
            "A05: Prevent injection",
            "Beginner",
            "A search field is used to look up records in a database.",
            "How should the query use the user's input?",
            [
                "Pass it as a parameter to a parameterized query.",
                "Concatenate it directly into the query string.",
                "Remove only spaces before concatenating it."
            ],
            0,
            "Keep user data separate from the query instructions.",
            "Parameterized queries treat input as data rather than executable query syntax."),
        new(
            "A06",
            "A06: Review secure design",
            "Intermediate",
            "A team is designing a feature that lets users share documents.",
            "What should the team do before implementation?",
            [
                "Identify trust boundaries, access rules, and likely misuse cases.",
                "Assume every signed-in user should access every document.",
                "Wait until release to define who can share documents."
            ],
            0,
            "Consider assets, roles, and how the feature could be misused.",
            "Threat modeling and clear security requirements help address risks before code is written."),
        new(
            "A07",
            "A07: Strengthen authentication",
            "Beginner",
            "A user signs out of an application on a shared computer.",
            "What should happen to the user's session?",
            [
                "The server invalidates the session token.",
                "The session remains valid until the browser is closed.",
                "The session identifier is shown to the user for safekeeping."
            ],
            0,
            "Signing out should end the server-recognized session, not just hide the page.",
            "Invalidating the session on sign-out reduces the chance that another person can reuse it."),
        new(
            "A08",
            "A08: Verify integrity",
            "Advanced",
            "A release process downloads an application update from a package source.",
            "What should the process do before trusting the update?",
            [
                "Verify its signature or integrity metadata using a trusted key.",
                "Trust it because the file name looks correct.",
                "Disable all verification to avoid update delays."
            ],
            0,
            "Verify the update's source and that it has not been altered.",
            "Signature and integrity checks help ensure that software or data comes from an expected source and has not changed."),
        new(
            "A09",
            "A09: Improve security logging",
            "Intermediate",
            "An application records sign-in events for incident review.",
            "Which logging practice is appropriate?",
            [
                "Record relevant events but exclude passwords, tokens, and other secrets.",
                "Write passwords to logs so support staff can diagnose sign-in failures.",
                "Allow every user to edit the audit log."
            ],
            0,
            "Logs help investigate events, but should not become another place secrets are exposed.",
            "Security logs should be useful, protected from tampering, and must not contain credentials or tokens."),
        new(
            "A10",
            "A10: Handle errors safely",
            "Advanced",
            "A service encounters an unexpected database error while handling a user request.",
            "What is a safe response?",
            [
                "Return a general error to the user and record protected diagnostic details in logs.",
                "Return the full exception and connection details to the user.",
                "Ignore the failure and report that the operation succeeded."
            ],
            0,
            "Give users enough information to understand that something failed, not internal secrets.",
            "Safe error handling avoids leaking internal details and accurately reports failures." )
    ];
}
