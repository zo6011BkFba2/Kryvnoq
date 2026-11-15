using System.Text.Json;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services;

// Keep starter exercises on the API side so every frontend receives the same trusted baseline content.
public static class ExerciseCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Each wrong option has its own explanation so feedback teaches why a decision is unsafe, not just that it is wrong.
    public static IReadOnlyList<Exercise> All { get; } =
    [
        Create("A01", "A01: Review access control", "Beginner",
            "A user can open another user's record by changing an identifier in a request.",
            "What is the most important control to verify?",
            [
                new("The server checks the current user's permission for the requested record.", "Authorization must be enforced for every requested record on the server."),
                new("The identifier is difficult to guess.", "Hard-to-guess identifiers are not an authorization control; an attacker may still obtain or predict one."),
                new("The page hides the record link from the user.", "Hiding a link changes only the interface. A direct request must still be checked by the server.")
            ],
            "The server checks the current user's permission for the requested record.",
            "A client-side change must not grant access by itself.",
            "Authorization must be checked on the server for each protected resource and action."),
        Create("A02", "A02: Harden configuration", "Beginner",
            "A deployment includes sample accounts and services that the application does not use.",
            "What is the safest next step?",
            [
                new("Disable unused features and remove sample accounts before deployment.", "Reducing unused accounts and services narrows the attack surface."),
                new("Leave them enabled in case they are useful later.", "Unused defaults can remain exposed and are often overlooked during maintenance."),
                new("Rely on users not discovering them.", "Security through obscurity does not disable a service or prevent it from being discovered.")
            ],
            "Disable unused features and remove sample accounts before deployment.",
            "Reduce the number of enabled features and accounts to what is required.",
            "Secure configuration removes defaults and functionality that the deployed application does not need."),
        Create("A03", "A03: Manage dependencies", "Intermediate",
            "A team is adding a third-party package to a production application.",
            "Which process best reduces supply-chain risk?",
            [
                new("Use a trusted source, record the version, and review updates and advisories.", "A controlled source and version make dependencies traceable and updates reviewable."),
                new("Always install the newest package without reviewing changes.", "Newness alone does not establish safety; unreviewed changes can introduce vulnerabilities or breaking behavior."),
                new("Copy package files from an unknown download site.", "An untrusted source provides no reliable provenance or integrity assurance.")
            ],
            "Use a trusted source, record the version, and review updates and advisories.",
            "Know where the package came from and which version is being built.",
            "Trusted sources, controlled versions, and reviewed updates help teams manage dependency risk."),
        Create("A04", "A04: Protect sensitive data", "Intermediate",
            "An application encrypts stored customer data.",
            "Where should the encryption key be kept?",
            [
                new("In a protected key store with access limited to the application that needs it.", "Separating key storage and limiting access helps protect the encrypted data."),
                new("In the same public repository as the application code.", "Anyone with repository access could obtain the key and decrypt copied data."),
                new("Inside each record next to the encrypted data.", "Storing the key beside its ciphertext defeats the separation encryption depends on.")
            ],
            "In a protected key store with access limited to the application that needs it.",
            "Protecting encrypted data also requires protecting the key separately.",
            "Keys should be managed separately from the data they protect, with restricted access and rotation when needed."),
        Create("A05", "A05: Prevent injection", "Beginner",
            "A search field is used to look up records in a database.",
            "How should the query use the user's input?",
            [
                new("Pass it as a parameter to a parameterized query.", "Parameters keep user data separate from query syntax."),
                new("Concatenate it directly into the query string.", "Concatenation can let input alter the structure and meaning of the query."),
                new("Remove only spaces before concatenating it.", "Removing spaces is not reliable validation and does not prevent other syntax from changing the query.")
            ],
            "Pass it as a parameter to a parameterized query.",
            "Keep user data separate from the query instructions.",
            "Parameterized queries treat input as data rather than executable query syntax."),
        Create("A06", "A06: Review secure design", "Intermediate",
            "A team is designing a feature that lets users share documents.",
            "What should the team do before implementation?",
            [
                new("Identify trust boundaries, access rules, and likely misuse cases.", "Defining assets, roles, and misuse cases helps the design address security before implementation."),
                new("Assume every signed-in user should access every document.", "Authentication establishes identity, not permission to access every resource."),
                new("Wait until release to define who can share documents.", "Late authorization decisions can leave fundamental design gaps that are costly to correct.")
            ],
            "Identify trust boundaries, access rules, and likely misuse cases.",
            "Consider assets, roles, and how the feature could be misused.",
            "Threat modeling and clear security requirements help address risks before code is written."),
        Create("A07", "A07: Strengthen authentication", "Beginner",
            "A user signs out of an application on a shared computer.",
            "What should happen to the user's session?",
            [
                new("The server invalidates the session token.", "Invalidation ensures the server no longer accepts the signed-out session."),
                new("The session remains valid until the browser is closed.", "A copied or otherwise reused token could remain valid even after the user believes they signed out."),
                new("The session identifier is shown to the user for safekeeping.", "Session identifiers are credentials and should not be exposed or shared.")
            ],
            "The server invalidates the session token.",
            "Signing out should end the server-recognized session, not just hide the page.",
            "Invalidating the session on sign-out reduces the chance that another person can reuse it."),
        Create("A08", "A08: Verify integrity", "Advanced",
            "A release process downloads an application update from a package source.",
            "What should the process do before trusting the update?",
            [
                new("Verify its signature or integrity metadata using a trusted key.", "Verification checks that the update came from an expected source and was not altered."),
                new("Trust it because the file name looks correct.", "Names can be copied or changed and do not prove source or integrity."),
                new("Disable all verification to avoid update delays.", "Skipping verification removes an important protection against tampered or substituted updates.")
            ],
            "Verify its signature or integrity metadata using a trusted key.",
            "Verify the update's source and that it has not been altered.",
            "Signature and integrity checks help ensure that software or data comes from an expected source and has not changed."),
        Create("A09", "A09: Improve security logging", "Intermediate",
            "An application records sign-in events for incident review.",
            "Which logging practice is appropriate?",
            [
                new("Record relevant events but exclude passwords, tokens, and other secrets.", "Useful, protected audit events support investigation without exposing credentials."),
                new("Write passwords to logs so support staff can diagnose sign-in failures.", "Logs are widely copied and retained; credentials there create another path to account compromise."),
                new("Allow every user to edit the audit log.", "Users able to alter audit records can conceal or falsify activity under investigation.")
            ],
            "Record relevant events but exclude passwords, tokens, and other secrets.",
            "Logs help investigate events, but should not become another place secrets are exposed.",
            "Security logs should be useful, protected from tampering, and must not contain credentials or tokens."),
        Create("A10", "A10: Handle errors safely", "Advanced",
            "A service encounters an unexpected database error while handling a user request.",
            "What is a safe response?",
            [
                new("Return a general error to the user and record protected diagnostic details in logs.", "This accurately communicates failure while keeping sensitive internals in protected diagnostics."),
                new("Return the full exception and connection details to the user.", "Exception details may reveal internal paths, schema, credentials, or infrastructure information."),
                new("Ignore the failure and report that the operation succeeded.", "A false success message misleads users and may cause them to rely on data that was never saved.")
            ],
            "Return a general error to the user and record protected diagnostic details in logs.",
            "Give users enough information to understand that something failed, not internal secrets.",
            "Safe error handling avoids leaking internal details and accurately reports failures.")
    ];

    // The relational Exercise row stores choices as JSON to keep option feedback adjacent to its answer text.
    public static string SerializeOptions(IReadOnlyList<ExerciseOption> options) => JsonSerializer.Serialize(options, JsonOptions);

    private static Exercise Create(
        string id,
        string title,
        string difficulty,
        string scenario,
        string question,
        IReadOnlyList<ExerciseOption> options,
        string correctAnswer,
        string hint,
        string explanation) => new()
        {
            Id = id,
            Title = title,
            Difficulty = difficulty,
            Scenario = scenario,
            Question = question,
            OptionsJson = SerializeOptions(options),
            CorrectAnswer = correctAnswer,
            Hint = hint,
            Explanation = explanation
        };
}
