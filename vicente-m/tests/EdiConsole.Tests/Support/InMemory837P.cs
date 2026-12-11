using EdiFabric.Templates.Hipaa5010;

namespace EdiConsole.Tests.Support;

/// <summary>
/// 837P transactions built in memory, for tests that spend no EdiFabric operation. Each loop has the segment that opens
/// it (its HL, CLM or LX), as the reader always gives it: without it, <c>IsValid</c> throws at every level. Everything
/// else is left out, so <c>IsValid</c> finds plenty to report from SNIP 2; these trees are for walking, not for passing.
/// </summary>
internal static class InMemory837P
{
    /// <summary>
    /// ST02 0001, one billing provider and two subscribers. Subscriber 1 is the patient on claims A (lines 1 and 2) and
    /// B (line 1); subscriber 2's dependent is the patient on claim C (line 1). The segments, numbered as
    /// <c>IsValid</c> numbers them: ST 1 · HL 2 (2000A) · HL 3 (2000B) · CLM A 4, LX 5, SV1 6, LX 7, SV1 8 · CLM B 9,
    /// LX 10, SV1 11 · HL 12 (2000B) · HL 13 (2000C) · CLM C 14, LX 15, SV1 16 · SE 17.
    /// </summary>
    public static TS837P TwoSubscribers() => new()
    {
        ST = new() { TransactionSetIdentifierCode_01 = "837", TransactionSetControlNumber_02 = "0001", ImplementationConventionPreference_03 = "005010X222A1" },
        Loop2000A =
        [
            new()
            {
                HL_BillingProviderHierarchicalLevel = new() { HierarchicalIDNumber_01 = "1", HierarchicalLevelCode_03 = "20", HierarchicalChildCode_04 = "1" },
                Loop2000B =
                [
                    new()
                    {
                        HL_SubscriberHierarchicalLevel = new() { HierarchicalIDNumber_01 = "2", HierarchicalParentIDNumber_02 = "1", HierarchicalLevelCode_03 = "22", HierarchicalChildCode_04 = "0" },
                        Loop2300 = [Claim("A", "100", "40"), Claim("B", "75")],
                    },
                    new()
                    {
                        HL_SubscriberHierarchicalLevel = new() { HierarchicalIDNumber_01 = "3", HierarchicalParentIDNumber_02 = "1", HierarchicalLevelCode_03 = "22", HierarchicalChildCode_04 = "1" },
                        Loop2000C =
                        [
                            new()
                            {
                                HL_PatientHierarchicalLevel = new() { HierarchicalIDNumber_01 = "4", HierarchicalParentIDNumber_02 = "3", HierarchicalLevelCode_03 = "23", HierarchicalChildCode_04 = "0" },
                                Loop2300 = [Claim("C", "60")],
                            },
                        ],
                    },
                ],
            },
        ],
        SE = new() { NumberofIncludedSegments_01 = "17", TransactionSetControlNumber_02 = "0001" },
    };

    /// <summary>A claim (2300): its CLM, and one service line (2400) per charge, each with its LX and SV1.</summary>
    public static Loop_2300_837P Claim(string clm01, params string[] lineCharges) => new()
    {
        CLM_ClaimInformation = new() { PatientControlNumber_01 = clm01, TotalClaimChargeAmount_02 = lineCharges.Sum(decimal.Parse).ToString() },
        Loop2400 =
        [
            .. lineCharges.Select((charge, i) => new Loop_2400_837P
            {
                LX_ServiceLineNumber = new() { AssignedNumber_01 = (i + 1).ToString() },
                SV1_ProfessionalService = new() { LineItemChargeAmount_02 = charge },
            }),
        ],
    };
}
