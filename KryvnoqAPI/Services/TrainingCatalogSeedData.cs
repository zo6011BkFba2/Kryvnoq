using System.Text.Json;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services;

public sealed class TrainingCatalogSeedData
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static readonly string[] ExerciseTypes = ["SingleChoice", "MultiSelect", "OrderedSteps", "ArtifactAnalysis"];
    private static readonly IReadOnlyDictionary<string, string> TechnicalGuidance = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["A01"] = "Correlate the application request ID with the authenticated subject, tenant and object-owner claims, authorization decision, and data-access audit record. HTTP 200 alone does not prove that protected content was returned; a 403 or 404 can also be an expected policy response. A hidden button or guessable identifier is not evidence of access. Close as a false positive only when the server-side policy decision and resource scope agree; escalate when an unauthorized response or data read is evidenced and preserve the relevant request and audit records.",
        ["A02"] = "Compare approved asset inventory and configuration-management records with listener bindings, enabled routes, exposed management interfaces, TLS settings, and security headers. A listener on 0.0.0.0 or a missing header can be expected in a controlled segment, so validate the intended network boundary and change record rather than probing the live service. Close after the owner confirms the approved baseline and monitoring shows the unintended exposure is removed; escalate if an unapproved path remains reachable in authoritative telemetry.",
        ["A03"] = "Record the package URL or component name, exact version, lockfile hash, SBOM source, registry, build ID, deployment time, signature result, and provenance-attestation status. Compare the advisory's affected range with the built and deployed artifact; a package name alone or a missing attestation does not establish a compromised build. Common traps include confusing a transitive dependency with a deployed component or relying on a mutable tag. Close only after trusted provenance or a supported update is verified in the deployed artifact and its owner records the evidence.",
        ["A04"] = "Use approved TLS and key-management telemetry: negotiated protocol and cipher, certificate subject/issuer/expiry, configuration version, key identifier (never the key), data classification, and transfer endpoint. HTTP status and port number do not establish encryption or exposure. Account for TLS termination at a proxy and internal service-to-service paths before declaring a failure. Close when the owner demonstrates the required protocol and key controls on the actual data path; escalate suspected disclosure with access evidence and avoid copying secrets into the case.",
        ["A05"] = "Correlate WAF decision, HTTP method and status (for example 403/blocked versus 2xx/processed), request or trace ID, application validation result, and database or command error telemetry. A rejected probe is not proof of compromise, while a missing trace is a visibility gap rather than proof of safety. Common noise includes scanners and malformed but unsuccessful requests. Close after application-owner evidence shows the request was safely rejected and logging is intact; escalate when correlated processing or data impact is established. Never replay a payload against production.",
        ["A06"] = "Inspect the documented trust boundaries, role and workflow state, policy version, transaction or correlation IDs, and audit records for the business invariant being tested. A single unusual sequence may be a legitimate exception or approved support workflow, so compare with owner-approved requirements and maintenance records. Avoid treating the absence of an abuse case in documentation as proof that the design is vulnerable. Close when the service owner demonstrates the invariant across relevant roles and failure paths; escalate a reproducible policy gap with bounded evidence and a tracked design action.",
        ["A07"] = "Correlate identity-provider event IDs, success and failure results, MFA challenge/denial, session or refresh-token issuance, device, source address, and time zone. On Windows, Security events 4624 and 4625 and authentication-provider records can provide context; Sysmon 1 may corroborate a process-led sign-in workflow. A VPN egress, travel, shared NAT, or new device can be benign. Confirm through a trusted channel and revoke only the affected session through approved authority. Close when the owner confirms activity and no unexplained session remains, or escalate with the sign-in sequence and token/session evidence.",
        ["A08"] = "Compare the deployed artifact's hash and signature with the approved release manifest, build ID, repository revision, and provenance record. Correlate Windows Security 4688 or Sysmon Event ID 1 process creation with Sysmon 11 file creation and Event ID 13 registry changes when relevant; use deployment and administrator audit events to establish who changed what and when. A legitimate hotfix or agent update may explain a new hash, but must be tied to an approved build. Close after verified restoration and integrity checks; escalate unexplained provenance or unauthorized changes while preserving the original artifact metadata.",
        ["A09"] = "Check source event time and event ID, collector receipt time, queue delay, parser/drop counters, rule version, alert routing, and acknowledgement audit. A known benign test event should be traceable end-to-end; for example, an approved test of Windows Security 4624 collection must not be confused with a production identity alert. Account for clock skew, planned maintenance, and delayed ingestion before calling a sensor silent. Close when the test event reaches the expected rule and owner with measured latency and no unexplained drops; escalate material coverage gaps with the affected interval and source.",
        ["A10"] = "Correlate HTTP 4xx/5xx outcome, request or trace ID, exception class, component version, dependency health, transaction rollback result, and sanitized server diagnostics. A client-visible 500 may be an expected handled failure; it is not evidence of data corruption without transaction and state evidence. Avoid sharing raw stack traces, tokens, or request secrets. Close when the owner verifies safe error handling, rollback or committed state, service health, and absence of sensitive detail in the response; escalate authorization bypass, partial writes, or unsafe default behavior supported by correlated records.",
        ["SOC-01"] = "Capture the alert ID, rule and detector version, event timestamp and ingestion timestamp, entity identifiers, and data-source health. Enrich with authoritative asset/user inventory, then correlate independent DNS, proxy, endpoint, and identity records; a reputation score or one anomaly is not a verdict. Common traps include clock skew, NAT, stale inventory, and duplicate alerts for one event. Close only with a documented evidence-backed benign explanation and healthy source telemetry; escalate when impact and confidence meet the incident threshold, recording owner, next action, and review time.",
        ["SOC-02"] = "Review EDR sensor health, process GUID, parent/child lineage, command line, signer, hash, file origin, and start time. Correlate Windows Security 4688 or Sysmon Event ID 1 process creation with Sysmon 3 network connections, 11 file creation, and 13 registry changes; check service and scheduled-task audit records when persistence is suspected. Approved software deployment, signed updaters, and shared tools often explain unusual process trees. Do not execute the file. Close when provenance and change records explain the activity and correlated telemetry is clean; escalate an unexplained lineage or persistence change with a preserved case snapshot.",
        ["SOC-03"] = "Correlate DNS query name/type, answer, resolver, TTL and timestamp with proxy destination, decision, user-agent, user, bytes and response status, plus endpoint connection duration and certificate metadata. A popular domain, CDN address, NXDOMAIN, or shared proxy egress can create misleading reputation or location signals. Check asset role and normal dependency baseline before blocking. Close when the destination and volume align with an approved service and no corroborating endpoint or identity signal remains; request a scoped owner-approved block or escalation when independent telemetry supports harmful activity.",
        ["SOC-04"] = "Preserve the original message and correlate Message-ID, mailbox audit, recipient list, Received chain, visible From and envelope sender, and SPF/DKIM/DMARC results. A single SPF pass does not validate display-name alignment, and forwarding can affect authentication results. Search mail telemetry for all recipients and correlate link interaction with identity-provider sign-ins and endpoint alerts; do not click links or open attachments on an analyst workstation. Close after scope and user impact are checked and the sender is supported by trusted evidence; escalate when message authenticity or recipient interaction remains suspicious.",
        ["SOC-05"] = "Review identity-provider event IDs and result codes, source/device context, MFA prompt and denial history, password-reset or recovery changes, and session/token issuance. Windows Security 4624/4625 and 4776 can supplement provider records but may reflect shared systems or cached credentials. Impossible-travel rules can be triggered by VPN or mobile egress. Confirm with the user through a known-good channel and act on the specific account/session only. Close with a confirmed legitimate explanation and no unexplained active session; escalate repeated denials followed by successful token issuance with the correlated timeline.",
        ["SOC-06"] = "Record Nessus plugin ID and name, CVE, host identity, scan time, port/protocol, severity, description, plugin_output, and solution as separate fields. Confirm asset ownership and installed version/configuration through an approved source; a banner may be stale, a host may be retired, or a backported vendor patch may retain an older version string. Do not treat plugin_output as remediation. Close a host instance only after a rescan or equivalent current-state evidence supports the vendor fix; track each affected host and preserve independent status and analyst note.",
        ["SOC-07"] = "Record the incident authority, asset/user identity, EDR isolation command and acknowledgement, identity session/token revocation result, network-control decision, timestamps, and business owner. A requested isolation is not proof that the endpoint stopped communicating: confirm sensor check-in, allowed management channel, and proxy/firewall telemetry. Avoid broad containment based only on an alert or reputation score, especially for shared services. Close the containment phase only when the expected traffic or session is demonstrably blocked, scope is rechecked for spread, rollback criteria are assigned, and the next owner accepts the handoff; escalate if the control is ineffective or impact expands."
    };

    public List<TutorialSeedData>? Tutorials { get; init; }
    public List<ExerciseSeedData>? Exercises { get; init; }

    public static async Task<TrainingCatalogSeedData> LoadAsync(
        string? filePath = null,
        CancellationToken cancellationToken = default)
    {
        filePath ??= Path.Combine(AppContext.BaseDirectory, "SeedData", "training-catalog.json");
        var json = await File.ReadAllTextAsync(filePath, cancellationToken);
        var catalog = JsonSerializer.Deserialize<TrainingCatalogSeedData>(json, JsonOptions)
            ?? throw new InvalidDataException($"Training seed data at '{filePath}' is empty.");

        foreach (var tutorial in catalog.Tutorials ?? [])
        {
            if (!string.IsNullOrWhiteSpace(tutorial.RelationalTags) || string.IsNullOrWhiteSpace(tutorial.Title))
                continue;
            var code = tutorial.Title.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            if (code.StartsWith('A') && code.Length >= 3)
                code = code[..3];
            tutorial.RelationalTags = $"{code},{tutorial.Title}";
        }
        foreach (var tutorial in catalog.Tutorials ?? [])
        {
            if (string.IsNullOrWhiteSpace(tutorial.Title))
                continue;
            var code = tutorial.Title.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            if (code.StartsWith('A') && code.Length >= 3)
                code = code[..3];
            if (TechnicalGuidance.TryGetValue(code, out var guidance) &&
                tutorial.StepByStepInstructions?.Contains("### Telemetry cues, pitfalls, and verification", StringComparison.Ordinal) != true)
                tutorial.StepByStepInstructions = $"{tutorial.StepByStepInstructions?.Trim()}\n\n### Telemetry cues, pitfalls, and verification\n> Telemetry: {guidance}";
        }

        catalog.Validate(filePath);
        return catalog;
    }

    public static string SerializeOptions(IReadOnlyList<ExerciseOption> options) =>
        JsonSerializer.Serialize(options, JsonOptions);

    public void Validate(string filePath)
    {
        if (Tutorials is null || Exercises is null)
            throw new InvalidDataException($"Training seed data at '{filePath}' must contain 'tutorials' and 'exercises' arrays.");

        if (Tutorials.Any(item => string.IsNullOrWhiteSpace(item.Title)))
            throw new InvalidDataException($"Every tutorial in '{filePath}' must have a title.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exercise in Exercises)
        {
            if (string.IsNullOrWhiteSpace(exercise.Id) || !ids.Add(exercise.Id))
                throw new InvalidDataException($"Every exercise in '{filePath}' must have a unique, non-empty id.");
            if (string.IsNullOrWhiteSpace(exercise.Title) || string.IsNullOrWhiteSpace(exercise.Difficulty) ||
                string.IsNullOrWhiteSpace(exercise.Scenario) || string.IsNullOrWhiteSpace(exercise.Question) ||
                string.IsNullOrWhiteSpace(exercise.CorrectAnswer) || string.IsNullOrWhiteSpace(exercise.Explanation))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' is missing required content.");
            if (!new[] { "Beginner", "Intermediate", "Advanced" }.Contains(exercise.Difficulty, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has an unsupported difficulty.");
            exercise.ExerciseType = string.IsNullOrWhiteSpace(exercise.ExerciseType) ? "SingleChoice" : exercise.ExerciseType.Trim();
            if (!ExerciseTypes.Contains(exercise.ExerciseType, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has unsupported type '{exercise.ExerciseType}'.");
            if (exercise.Options is null || exercise.Options.Count < 2 ||
                exercise.Options.Any(option => option is null || string.IsNullOrWhiteSpace(option.Text) || string.IsNullOrWhiteSpace(option.Feedback)) ||
                exercise.Options.Select(option => option.Text).Distinct(StringComparer.Ordinal).Count() != exercise.Options.Count)
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' must have at least two unique options with feedback.");
            var correctAnswers = exercise.CorrectAnswer.Split(" || ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (exercise.ExerciseType.Equals("MultiSelect", StringComparison.OrdinalIgnoreCase))
            {
                if (correctAnswers.Length < 2 || correctAnswers.Distinct(StringComparer.Ordinal).Count() != correctAnswers.Length ||
                    correctAnswers.Any(answer => !exercise.Options.Any(option => string.Equals(option.Text, answer, StringComparison.Ordinal))))
                    throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' must list at least two exact valid answers separated by ' || '.");
            }
            else if (exercise.ExerciseType.Equals("OrderedSteps", StringComparison.OrdinalIgnoreCase))
            {
                if (correctAnswers.Length != exercise.Options.Count ||
                    !correctAnswers.SequenceEqual(exercise.Options.Select(option => option.Text), StringComparer.Ordinal))
                    throw new InvalidDataException($"OrderedSteps exercise '{exercise.Id}' must store every option in the correct order in CorrectAnswer, separated by ' || '.");
            }
            else if (correctAnswers.Length != 1 || !exercise.Options.Any(option => string.Equals(option.Text, exercise.CorrectAnswer, StringComparison.Ordinal)))
            {
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has a correct answer that does not match one option.");
            }

            if (exercise.ExerciseType.Equals("ArtifactAnalysis", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(exercise.ArtifactContent))
                throw new InvalidDataException($"ArtifactAnalysis exercise '{exercise.Id}' in '{filePath}' requires ArtifactContent.");
        }
    }
}

public sealed class TutorialSeedData
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? StepByStepInstructions { get; set; }
    public string? RelationalTags { get; set; }
}

public sealed class ExerciseSeedData
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Difficulty { get; set; }
    public string? Scenario { get; set; }
    public string? Question { get; set; }
    public List<ExerciseOption>? Options { get; set; }
    public string? CorrectAnswer { get; set; }
    public string? Hint { get; set; }
    public string? Explanation { get; set; }
    public string? ExerciseType { get; set; } = "SingleChoice";
    public string? ArtifactContent { get; set; }
    public string? TutorialTitle { get; set; }
}
