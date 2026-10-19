using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

public static class TutorialCatalogSeeder
{
    private static readonly Tutorial[] Tutorials =
    [
        new()
        {
            Title = "A01: Review access control",
            Description = "Check that users and services can access only the resources and actions allowed for their role.",
            StepByStepInstructions = "1. List the roles and the data each role should access.\n2. Verify authorization on the server for every sensitive action.\n3. Test access with different authorized roles in a training environment.\n4. Record and correct any unintended access.",
            RelationalTags = "A01,Access Control"
        },
        new()
        {
            Title = "A02: Harden application configuration",
            Description = "Reduce risk from unsafe defaults, unnecessary features, and inconsistent configuration.",
            StepByStepInstructions = "1. Compare configuration with the product's secure deployment guidance.\n2. Disable unused services, sample accounts, and features.\n3. Restrict administrative interfaces and review permissions.\n4. Recheck configuration after deployment changes.",
            RelationalTags = "A02,Security Configuration"
        },
        new()
        {
            Title = "A03: Manage software dependencies",
            Description = "Track third-party components and use a controlled process for updates and builds.",
            StepByStepInstructions = "1. Inventory direct and transitive dependencies.\n2. Use trusted package sources and lock dependency versions.\n3. Review security advisories and update supported components.\n4. Verify and test changes before release.",
            RelationalTags = "A03,Supply Chain,Dependencies"
        },
        new()
        {
            Title = "A04: Protect sensitive data",
            Description = "Use appropriate cryptography and protect the keys that safeguard sensitive information.",
            StepByStepInstructions = "1. Identify sensitive data and where it is stored or transmitted.\n2. Use current, approved cryptographic libraries and protocols.\n3. Store keys separately from protected data and limit key access.\n4. Remove sensitive data that is no longer needed.",
            RelationalTags = "A04,Cryptography,Data Protection"
        },
        new()
        {
            Title = "A05: Prevent injection flaws",
            Description = "Keep untrusted input separate from commands and queries that the application executes.",
            StepByStepInstructions = "1. Identify inputs used in database queries, commands, or templates.\n2. Use parameterized APIs instead of building commands from strings.\n3. Validate input against expected types and ranges.\n4. Test expected and unexpected input in an isolated environment.",
            RelationalTags = "A05,Injection,Input Validation"
        },
        new()
        {
            Title = "A06: Review security design",
            Description = "Include security requirements and misuse cases when designing features and system boundaries.",
            StepByStepInstructions = "1. Identify important assets, trust boundaries, and user roles.\n2. Consider how each feature could be misused.\n3. Choose controls that address the identified risks.\n4. Revisit assumptions when the design or environment changes.",
            RelationalTags = "A06,Secure Design"
        },
        new()
        {
            Title = "A07: Strengthen authentication",
            Description = "Protect account verification, credentials, and session handling.",
            StepByStepInstructions = "1. Require strong authentication for sensitive accounts and actions.\n2. Store passwords using a dedicated, current password-hashing library.\n3. Use secure session settings and expire sessions appropriately.\n4. Provide safe account recovery and monitor repeated failures.",
            RelationalTags = "A07,Authentication,Session Management"
        },
        new()
        {
            Title = "A08: Verify software and data integrity",
            Description = "Check the source and integrity of software, updates, and important data before trusting them.",
            StepByStepInstructions = "1. Obtain packages and updates from trusted sources.\n2. Verify signatures or integrity metadata when provided.\n3. Restrict who can modify build and release processes.\n4. Review and test changes before deployment.",
            RelationalTags = "A08,Integrity,Updates"
        },
        new()
        {
            Title = "A09: Improve security logging",
            Description = "Record security-relevant events and alert on activity that needs review.",
            StepByStepInstructions = "1. Identify authentication, authorization, and administrative events to record.\n2. Exclude passwords, tokens, and other secrets from logs.\n3. Protect log access and retention.\n4. Test that alerts reach the responsible team.",
            RelationalTags = "A09,Logging,Monitoring"
        },
        new()
        {
            Title = "A10: Handle errors safely",
            Description = "Make failures predictable without exposing sensitive internals or leaving unsafe state.",
            StepByStepInstructions = "1. Define expected behavior for invalid input and unavailable dependencies.\n2. Return safe, consistent error messages to users.\n3. Keep diagnostic details in protected logs.\n4. Test that failures do not bypass authorization or data checks.",
            RelationalTags = "A10,Error Handling"
        }
    ];

    public static async Task SeedAsync(AppDbContext database)
    {
        var existingTitles = await database.Tutorials
            .Where(tutorial => tutorial.Title != null)
            .Select(tutorial => tutorial.Title!)
            .ToListAsync();
        var titleSet = new HashSet<string>(existingTitles, StringComparer.OrdinalIgnoreCase);
        var missingTutorials = Tutorials
            .Where(tutorial => titleSet.Add(tutorial.Title!))
            .ToArray();

        if (missingTutorials.Length == 0)
            return;

        database.Tutorials.AddRange(missingTutorials);
        await database.SaveChangesAsync();
    }
}
