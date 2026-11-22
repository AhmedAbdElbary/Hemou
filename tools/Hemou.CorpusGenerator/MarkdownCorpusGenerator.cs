namespace Hemou.CorpusGenerator;

public sealed class MarkdownCorpusGenerator
{
    public string GeneratePumpSkidRunbook() =>
        """
        # Pump Skid P-101 Commissioning Runbook

        ## Overview
        This synthetic runbook covers pre-commissioning checks for pump skid **P-101** under project `PRJ-1234`.

        ## Reference Documents
        - General Arrangement Drawing: `1234-ME-DWG-001`
        - Piping Specification: `SP-200`
        - Material Certificates: `MTC-2026-0041`, `MTC-2026-0042`

        ## Pre-Start Checklist
        1. Verify mechanical seal flush line isolation valves are open.
        2. Confirm hydrostatic test completion per `SP-200` clause `4.2`.
        3. Record motor insulation resistance prior to bump test.
        """;
}
