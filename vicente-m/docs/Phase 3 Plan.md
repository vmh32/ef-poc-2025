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
       └─ 3. transaction rules, each at its SNIP level and above:
               SNIP 4   SBR02 18 → NM102 1 and DMG · NM102 1 → NM109 · SV107 → HI
               SNIP 5   place of service · ICD-10-CM · HCPCS      one value against a list: never skipped
               SNIP 7   a partner's lists                          one value against a list: never skipped
               policy   billing NPI required                       at every level
```

Every rule of ours has the same shape. A transaction rule receives the transaction and its envelope; an envelope rule
receives the reader's envelope instead (`IValidationRule<Interchange>`: the ISA, each group's GS, ST02 and ST03 and GE,
and the IEA).

```csharp
public interface IValidationRule<in TInput>
{
    byte? SnipLevel { get; }                       // 1–7; null = policy, which runs at every level
    bool SkipOnStructuralError => true;            // the gate; false for one value against a list
    IEnumerable<ValidationIssue> Check(TInput input);
}

public sealed record TransactionContext(TS837P Transaction, ISA Isa, GS Gs);
```

A simple rule, from step 3:

```csharp
// SNIP 4: a subscriber who is a person (NM102 = 1) needs a member ID (NM109).
public sealed class SubscriberIdRequiredRule : IValidationRule<TransactionContext>
{
    public byte? SnipLevel => 4;

    public IEnumerable<ValidationIssue> Check(TransactionContext context)
    {
        foreach (var billingProvider in context.Transaction.Loop2000A)
        foreach (var subscriber in billingProvider.Loop2000B)
        {
            var nm1 = subscriber.AllNM1.Loop2010BA.NM1_SubscriberName;
            if (nm1.EntityTypeQualifier_02 == "1" && string.IsNullOrEmpty(nm1.ResponseContactIdentifier_09))
                yield return new ValidationIssue
                {
                    TransactionSetControlNumber = context.Transaction.ST.TransactionSetControlNumber_02,
                    Segment = "NM1", LoopId = "2010BA", ElementPosition = 9,   // no SegmentPosition: not recorded
                    Code = "SubscriberIdMissing",
                    Message = $"Subscriber HL {subscriber.HL_SubscriberHierarchicalLevel.HierarchicalIDNumber_01}: " +
                              "NM109 (member ID) is required when NM102 = 1 (a person).",
                };
        }
    }
}
```

Each rule is registered in DI with one line, and its validator runs every registered rule:

```csharp
services.AddSingleton<IValidationRule<TransactionContext>, SubscriberIdRequiredRule>();
```

A rule that checks one value against a list differs in two ways: it sets `SkipOnStructuralError => false`, and it gets
its list through its constructor (for example, CMS's place-of-service codes).

## Steps

Each step is exercised against the samples and comes with its tests and docs.

1. **Envelope**, read with EdiFabric's reader: the parser passes its ISA, GS, GE and IEA through (today it ignores GS,
   GE and IEA), and the envelope is judged before any `IsValid`.
   - First, check how the reader reports a file that isn't X12 at all: it must still become `InterchangeHeaderMissing`.
   - `ISA/GS.Validate()` with HIPAA's code lists.
   - Our comparisons: the trailers and counts, ST02 unique in its group, ST03 = GS08.
   - `Ingestion:StopOnEnvelopeIssues` (default `true`).
2. **Rule mechanism:** `IValidationRule<T>`, as in "The flow and our rules". Every rule of ours uses it: the envelope's
   comparisons, SNIP 4, 5 and 7, and policy.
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

## Deferred

- Fingerprinting whole transactions, to catch the same content re-sent under new control numbers.
- A duplicate-claim rule (CLM01 + billing NPI, except replacements and voids). No partner guide asks for it, and
  CLM01, Meritain's "Patient Account Number", may repeat across a patient's visits, so the key needs more design.

## Notes on the guide

- ISA08 says `161264154` and GS03 says `161216454`. Meritain's 837I guide uses `161216454` for both, so this is
  probably a typo: confirm it before configuring.
- Meritain sends 999 acknowledgments, and 277CA ones on request. We don't produce acknowledgments in this phase.
