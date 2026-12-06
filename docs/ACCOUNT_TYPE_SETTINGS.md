# Therapist and client accounts

Public email registration and Google or Apple signup create therapist accounts.
Therapists create client sign-ins from Clients. Signup, sign-in, and Settings
use the assigned account role automatically.

The `0056_retire_personal_accounts` API migration moves existing Personal accounts
to the therapist role on the same account IDs and creates missing therapist
profiles. Existing client accounts and professional profiles are preserved.

During rollout, Unity can upgrade an existing Personal account through the
authenticated profile endpoint on an older API. Unity shows therapist tools
after the server confirms the role. The API migration applies the rule across
all accounts, including ones that have yet to sign in again.
