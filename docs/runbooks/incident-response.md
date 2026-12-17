# Incident response

1. **Acknowledge** the page within 5 minutes. Open an incident channel (`#inc-YYYYMMDD-short-name`).
2. **Assign roles:** an Incident Commander (coordinates and decides) and an Ops lead (hands on keyboard). On a small team one person can hold both, but say so.
3. **Stabilize before you diagnose.** In priority order:
   - The last deploy is suspect: roll back (`docs/DEPLOYMENT.md` → Rolling back).
   - One bad pod: `kubectl delete pod` and let Kubernetes replace it.
   - Overload: raise the HPA `maxReplicas` or the node group maximum.
4. **Communicate:** post status every 30 minutes: impact, what we know, the next update time. If customer-facing, update the status page.
5. **Resolve:** confirm the alert has cleared and the SLO dashboards are back to normal.
6. **Postmortem** within 5 business days. Make it blameless: timeline, root cause, what went well, action items with owners and dates. Then update the runbook that should have helped.

Severity guide: **SEV1** means data wrong or unavailable for most users. **SEV2** means degraded (stale candles, slow) or a subset of users affected. **SEV3** means no user impact yet (DLQ growth, a single pod crash-looping).
