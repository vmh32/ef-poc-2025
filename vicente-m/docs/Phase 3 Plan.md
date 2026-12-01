# Phase 3: SNIP validation plan

**Reference guide:** [Meritain Health, 837 Professional Companion Guide, v2.0](https://meritain.com/wp-content/uploads/2024/09/837-5010-IB-Professional-Health-Care-Claim-Companion-Guide.pdf).
It lists the 837P's fields with their usage (required, situational, not used) and the values Meritain accepts. We use
it in two ways:

- as a free stand-in for HIPAA's own guide (X12's TR3 005010X222A1, which X12 sells);
- as a real partner's rules (SNIP 7).

## Who checks what

| SNIP | What | Checked by | Example from the guide |
|---|---|---|---|
| 1 | X12 syntax; envelope trailers against headers | EdiFabric (reader, `IsValid`); our envelope comparisons | IEA02 = ISA13; GE01 = number of transactions |
| 2 | HIPAA's values, lengths and usage | EdiFabric `IsValid`; for the envelope, `ISA/GS.Validate()` with HIPAA's code lists | ISA12 `00501`, GS08 `005010X222A1` |
| 3 | Balancing | EdiFabric (a rule in its template) | CLM02 = sum of SV102 |
| 4 | Rules between segments | our rules, after `IsValid` | SBR02 `18` → subscriber NM102 `1` |
| 5 | External code sets | our rules, after `IsValid`, with CMS lists | place of service (CLM05-1, SV105), ICD-10-CM (HI), HCPCS (SV101-2): the guide gives no list for them |
| 6 | Service-type rules | not planned yet | — |
| 7 | Partner rules | the envelope: `ISA/GS.Validate()` with the partner's lists; the transaction: our rules, after `IsValid` | ISA01 `00`, ISA07 `30`, ISA11 `^`, ISA16 `:`, Meritain's receiver ID in ISA08 and GS03 |

`Ingestion:SnipLevel` goes from 1–4 to 1–7. EdiFabric runs at `min(level, 4)` with no code lists of ours, and each of
our checks runs once the level reaches its own. Keeping SNIP 5–7 out of `IsValid` means that a 999 built from it, if
we ever send one, carries SNIP 1–4 only; claim-level findings belong in a 277.

## The flow and our rules

```
For each file
 ├─ A. Envelope, once per file (step 1)
 │     ├─ EdiFabric's reader reads the whole file; its ISA, GS, GE and IEA are kept
 │     ├─ ISA.Validate() / GS.Validate() with HIPAA's lists, plus the partner's envelope values
 │     └─ envelope rules: trailers and counts · ST02 unique in its group · ST03 = GS08
 │     a bad envelope stops the file here by default (StopOnEnvelopeIssues = true)
 │
 └─ B. Transaction, once per transaction
       ├─ 1. IsValid at min(level, 4)     ST…SE only: EdiFabric's SNIP 1–4, no lists of ours
       ├─ 2. gate: a structural error?    yes → skip the rules that compare values
       └─ 3. one walk through the transaction, running each rule at its level (below)
```

### The walk

The validator walks each transaction once, with nested loops that follow the 837P. At each level it builds a
**scope**: the loop it's in, plus a link to the level above (`Parent`). Then it runs the rules registered for that
scope:

```
the transaction                      → TransactionScope: no rule planned yet
 └─ each billing provider (2000A)    → BillingProviderScope: billing NPI required (policy)
     └─ each subscriber (2000B)      → SubscriberScope: SBR02 18 → NM102 1 and DMG · NM102 1 → NM109
         └─ each claim (2300)        → ClaimScope: place of service (CLM05-1) · ICD-10-CM (HI)
             └─ each line (2400)     → ServiceLineScope: SV107 → HI · place of service (SV105) · HCPCS (SV101-2)
```

- **Rules never loop over the transaction.** A rule gets one scope, and climbs up through `Parent` when it needs a
  higher level: the SV107 rule reads its claim's HI that way.
- **Claims sit in two places:** under the subscriber, or under a dependent (2000C). The walk visits both, so no rule
  has to remember.
- **The level and the gate are checked once per transaction**, before the walk, for each scope's rules.
- **A partner's list runs at the level of its element**, for example SBR09 at the subscriber.

The envelope works the same way, with two scopes: the interchange (ISA…IEA) and each group (GS…GE).

### A rule

```csharp
public interface IValidationRule<in TScope>
{
    byte? SnipLevel { get; }                       // 1–7; null = policy, which runs at every level
    bool SkipOnStructuralError => true;            // the gate; false for one value against a list
    IEnumerable<ValidationIssue> Check(TScope scope);
}

// One scope per level: the object at that level (Loop), its parent, and shortcuts to the levels above.
public sealed record TransactionScope(TS837P Loop, ISA Isa, GS Gs);
public sealed record BillingProviderScope(TransactionScope Parent, Loop_2000A_837P Loop)
{
    public TransactionScope Transaction => Parent;
}
public sealed record SubscriberScope(BillingProviderScope Parent, Loop_2000B_837P Loop)
{
    public TransactionScope Transaction => Parent.Transaction;
}
// Patient: the dependent (2000C) the claim is for; null when the subscriber is the patient.
public sealed record ClaimScope(SubscriberScope Parent, Loop_2000C_837P? Patient, Loop_2300_837P Loop)
{
    public SubscriberScope Subscriber => Parent;
    public TransactionScope Transaction => Parent.Transaction;
}
public sealed record ServiceLineScope(ClaimScope Parent, Loop_2400_837P Loop)
{
    public ClaimScope Claim => Parent;
    public SubscriberScope Subscriber => Parent.Subscriber;
    public TransactionScope Transaction => Parent.Transaction;
}
```

A simple rule, from step 3. It has no loop: it checks the one subscriber it's given.

```csharp
// SNIP 4: a subscriber who is a person (NM102 = 1) needs a member ID (NM109).
public sealed class SubscriberIdRequiredRule : IValidationRule<SubscriberScope>
{
    public byte? SnipLevel => 4;

    public IEnumerable<ValidationIssue> Check(SubscriberScope scope)
    {
        var nm1 = scope.Loop.AllNM1.Loop2010BA.NM1_SubscriberName;
        if (nm1.EntityTypeQualifier_02 == "1" && string.IsNullOrEmpty(nm1.ResponseContactIdentifier_09))
            yield return scope.Issue("NM1", "2010BA", 9, "SubscriberIdMissing",
                "NM109 (member ID) is required when NM102 = 1 (a person).");
    }
}
```

`scope.Issue(...)` is a small helper every scope has. It adds what every row needs: ST02, and where we are (for
example "Subscriber HL 2").

**How a rule reaches other data.** Data from the file starts at the rule's scope; everything else comes through its
constructor:

| A rule needs | It uses | Example |
|---|---|---|
| Its own level | `scope.Loop` | the subscriber rule above reads its NM1 |
| Something inside its level | `scope.Loop`, going down | a claim rule reads its lines, when the check is about the claim as a whole |
| A level above | the shortcuts `scope.Claim`, `scope.Subscriber`, `scope.Transaction` (built on `Parent`) | the SV107 rule below reads its claim's HI |
| The envelope (sender, version) | `scope.Transaction.Isa` and `.Gs` | a partner rule checks who sent the file |
| A sibling, such as another claim | nothing: the rule belongs one level up, where it can loop | "CLM01 unique in a transaction" would be a transaction rule |
| Code lists, partner settings, history | its constructor (DI) | `PlaceOfServiceRule(ICodeSets codeSets)` |

**Rule of thumb:** if a rule keeps reaching sideways, it sits at the wrong level; move it up one scope.

Context that isn't a level of its own, such as the dependent (2000C) a claim is for, is passed in by the walk:
`ClaimScope.Patient`.

A rule that climbs, also from step 3. It runs once per service line, and reads its claim's diagnoses through
`scope.Claim`:

```csharp
// SNIP 4: every SV107 pointer must refer to a diagnosis the claim has (HI01–HI12).
public sealed class DiagnosisPointerRule : IValidationRule<ServiceLineScope>
{
    public byte? SnipLevel => 4;

    public IEnumerable<ValidationIssue> Check(ServiceLineScope scope)
    {
        var hi = scope.Claim.Loop.AllHI.HI_HealthCareDiagnosisCode;                     // up: the claim's HI
        C022?[] diagnoses =
        [
            hi.HealthCareCodeInformation_01, hi.HealthCareCodeInformation_02, hi.HealthCareCodeInformation_03,
            hi.HealthCareCodeInformation_04, hi.HealthCareCodeInformation_05, hi.HealthCareCodeInformation_06,
            hi.HealthCareCodeInformation_07, hi.HealthCareCodeInformation_08, hi.HealthCareCodeInformation_09,
            hi.HealthCareCodeInformation_10, hi.HealthCareCodeInformation_11, hi.HealthCareCodeInformation_12,
        ];
        var sv107 = scope.Loop.SV1_ProfessionalService.CompositeDiagnosisCodePointer_07;   // this line's pointers
        string?[] pointers =
        [
            sv107.DiagnosisCodePointer_01, sv107.DiagnosisCodePointer_02,
            sv107.DiagnosisCodePointer_03, sv107.DiagnosisCodePointer_04,
        ];

        foreach (var pointer in pointers)                         // a non-number is EdiFabric's to report
            if (byte.TryParse(pointer, out var n) && (n is < 1 or > 12 || diagnoses[n - 1] is null))
                yield return scope.Issue("SV1", "2400", 7, "InvalidDiagnosisPointer",
                    $"SV107 points to diagnosis {n}, which the claim doesn't have.");
    }
}
```

The type a rule implements decides where it runs. Registering it in DI takes one line:

```csharp
services.AddSingleton<IValidationRule<SubscriberScope>, SubscriberIdRequiredRule>();   // once per subscriber
services.AddSingleton<IValidationRule<ServiceLineScope>, DiagnosisPointerRule>();      // once per service line
```

A rule that checks one value against a list differs in two ways: it sets `SkipOnStructuralError => false`, and it gets
its list through its constructor (for example, CMS's place-of-service codes). Place of service is checked at two
levels, so its rule implements both `IValidationRule<ClaimScope>` and `IValidationRule<ServiceLineScope>`.

## Steps

Each step is exercised against the samples and comes with its tests and docs.

1. **Envelope**, read with EdiFabric's reader: the parser passes its ISA, GS, GE and IEA through (today it ignores GS,
   GE and IEA), and the envelope is judged before any `IsValid`.
   - First, check how the reader reports a file that isn't X12 at all: it must still become `InterchangeHeaderMissing`.
   - `ISA/GS.Validate()` with HIPAA's code lists.
   - Our comparisons: the trailers and counts, ST02 unique in its group, ST03 = GS08.
   - `Ingestion:StopOnEnvelopeIssues` (default `true`).
2. **Rule mechanism:** the scopes, the walk and `IValidationRule<TScope>`, as in "The flow and our rules". Every rule of
   ours uses it: the envelope's comparisons, SNIP 4, 5 and 7, and policy.
3. **SNIP 4 rules.**
   - SBR02 = `18` requires subscriber NM102 = `1`, and the subscriber's DMG.
   - Subscriber NM102 = `1` requires NM109.
   - Every SV107 pointer refers to an existing HI code.

   `BillingProvider.Npi` and `Subscriber.MemberId` become optional, and the mapper keeps SV101-1.
4. **SNIP 5 rules**, after `IsValid`: place of service (CLM05-1, SV105), ICD-10-CM (HI) and HCPCS (SV101-2), checked
   against CMS lists loaded at startup. Active from level 5. Their issues name the claim (CLM01), with no segment
   position.
5. **SNIP 7: a Meritain profile** in configuration.
   - Its envelope values, through `ISA/GS.Validate()` (step 1).
   - Any list it narrows inside the transaction, as our rules after `IsValid`.
   - "Billing NPI required", as a policy rule.
6. **README:** the new settings. New log events also go in [log-events.md](log-events.md).

## Decided

- The envelope is checked first. By default, a bad envelope stops the file before its transactions are validated.
- A file is accepted or rejected as a whole. (Meritain rejects per transaction; we keep per file.)
- Envelope issues use the existing issue columns.
- SNIP 5 and 7 run as our rules after `IsValid`, not inside it through EdiFabric's code-list maps: a 999 should carry
  SNIP 1–4 only, and whatever runs inside `IsValid` would end up in one.
- The envelope is read with EdiFabric's reader. It returns every envelope segment, broken or not, so all our envelope
  checks work on its output.
- The gate: when `IsValid` finds a structural error, our rules that compare values (SNIP 4, policy) are skipped. For
  example, if a claim's HI segment is missing, `IsValid` reports it once, and the SV107 pointer rule doesn't add a
  "points to nothing" error for every service line of that claim.
- Rules that check one value against a list (SNIP 5, a partner's lists) aren't gated: a code is right or wrong
  whatever else is broken.
- Each rule declares its scope: the level it checks, such as a subscriber or a claim. One walk per transaction runs
  every rule at its level, so no rule loops over the transaction.

## Deferred

- Fingerprinting whole transactions, to catch the same content re-sent under new control numbers.
- A duplicate-claim rule (CLM01 + billing NPI, except replacements and voids). No partner guide asks for it, and
  CLM01, Meritain's "Patient Account Number", may repeat across a patient's visits, so the key needs more design.

## Notes on the guide

- ISA08 says `161264154` and GS03 says `161216454`. Meritain's 837I guide uses `161216454` for both, so this is
  probably a typo: confirm it before configuring.
- Meritain sends 999 acknowledgments, and 277CA ones on request. We don't produce acknowledgments in this phase.
