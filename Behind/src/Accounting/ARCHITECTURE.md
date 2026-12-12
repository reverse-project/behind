# Family expense tracking architecture

**Status:** Discussion draft; the family-space, membership, category and
expense domain model is implemented. Spaces and permission assignments have
storage and migrations; APIs, expense persistence and user interfaces are
not yet available. This document proposes behavior and boundaries; it does not
define a released API or storage format.

## 1. Purpose and scope

The Accounting module tracks family expenses. Family members can manually
record expenses, organize them into categories and review the spending they
are allowed to see. A user can participate in more than one family space;
each space and its expenses remain separate.

The initial scope is manual expense tracking and simple summaries. Bank
connections, payment initiation, account balances, income, transfers, savings
and budgets are not part of this design.

## 2. Integration with Behind

Use one Accounting module with the existing Common, Domain, Database,
Database.Sqlite, Database.Postgres and WebApi project structure. The host
loads it through its module descriptor and shared module interfaces. Its
tables and migrations join the host's flattened database context; the module
does not create its own database or depend directly on Core.

Use Behind's authenticated identity, grants, module availability, audit,
localization and frontend integration mechanisms. Use shared module interfaces
to access identity rather than referencing Core implementation types.

Core subaccounts define family relationships. Anyone with the required system
grants can use their own space, including users without subaccounts. Another
user is eligible only while directly linked to the space owner as a
subaccount. `IModuleFamilyRelationships` checks the current relationship
without exposing Core tables or relying on profile-switching privileges.

## 3. Expense model

| Concept | Responsibility |
| --- | --- |
| Family space | Isolation boundary for members, categories and expenses |
| Permission assignment | A user's explicit accounting permissions in a space; it does not create a family relationship |
| Expense | A manually recorded spending amount, currency, date, description and category in one space |
| Category | A space-owned classification for organizing expenses |

Each expense has a stable versioned identity and belongs to exactly one space.
The expense date is a calendar date, distinct from audit timestamps.
Created and updated times come from the audit log, not separate entity fields.
Editing an expense creates a new version and requires the caller-observed
version so concurrent edits cannot silently overwrite one another.

Amounts use decimal or integer minor units, never floating point. Each amount
has a valid ISO currency and follows its currency's precision rules. Do not
silently round invalid input. Summaries group totals by currency; they never
sum different currencies or assume an exchange rate.

Categories are scoped to a space. Creating or changing a category must not
grant access to expenses, and removing a category must not silently erase
expense history. The handling of an expense whose category is removed must be
specified before that operation is implemented.

## 4. Access and family privacy

Require both Behind's system grants and explicit per-family accounting
permissions. `Accounting.Read` and `ViewExpenses` permit reading;
`Accounting.Write` combines with `CreateExpenses`, `EditOwnExpenses`, or
`ManageCategories` for those actions. `Accounting.Manage` and
`EditAnyExpenses` permit editing other participants' expenses. Only the space
owner with `Accounting.Manage` can change family permission assignments.
Owners have all family permissions, but never bypass system grants.

The owner must remain an active user; no subaccount link is required for their
own space, even if they are themselves a subaccount. Every other participant
must have a current direct Core subaccount link to the owner, who must be an
unlinked primary account for shared access. The owner explicitly grants
permissions separately in each space; an assignment is not itself a family
link. Unlinking denies shared access immediately, and relinking restores any
previously granted permissions. A shared child's links and accounting
permissions are independent for each primary.

The Accounting grant area is registered with the Web host and its migrator;
normal users are not granted access by default. `AccountingAuthorization`
checks the current identity, system grant, family permission and live
relationship. It is a foundation for future endpoints, not an API: no
accounting endpoint exists yet. Future
operations must call it on every request and supply the current assignment
loaded server-side, never one supplied by the caller. Permission grants to a
member must check the member's active link. Lists, counts, categories and
summaries must enforce the same checks; permission changes must be audited.
Domain methods enforce family permissions and space boundaries but do not
evaluate system grants or query Core relationships themselves.

`FamilySpaceStore` is an internal persistence building block, not an
authorization boundary. Its callers must check module availability, identity,
system grants and current family links before using or returning its data.
Permission changes must check the owner's and target's current relationship
inside the same serializable transaction as the write, so concurrent unlinking
cannot silently authorize a stale change. When an outer transaction is used,
its caller owns rollback and must handle database serialization or uniqueness
errors as conflicts. No public operations currently expose this store.

Individual-expense visibility and child transition and consent policies are
not implemented and must be decided before release. Do not cache expense data
or authorization decisions in shared caches.

## 5. Persistence and operations

- Follow Behind's versioned entity, audit, soft-delete, restore, permanent
  deletion and optimistic-concurrency conventions. Apply module migrations to
  the host database on both SQLite and PostgreSQL.
- Restrict raw database administration and mark sensitive fields appropriately.
  Do not put expense descriptions or other private details in logs or
  notifications.
- Spaces and assignments are versioned, audited and read-only in the raw
  editor; sensitive columns are masked. Audit labels are generic rather than
  revealing space names or members. Assignment creation is unique per
  space/user, and updates require the observed version. The store uses a
  specialized write path rather than the generic versioned command because it
  must atomically check the space/user pair and preserve old assignments.
  When it owns the transaction, pending changes must be saved before calling
  `SaveMembership`; callers must reload after a successful update or conflict.
- Space and assignment deletion, restoration and retention are not exposed
  yet. Existing assignments are retained across unlinking and relinking.
- Define retention, backup, restore and permanent deletion policies before
  release, including how deleted expenses and audit history are handled.
- Externally documented APIs and data formats require separately versioned
  contracts, schemas and migration guidance under repository conventions.
  This draft intentionally fixes no wire format.

## 6. Delivery and verification

1. Expose space and permission operations with system grants, family
   permissions and, for shared access, live subaccount links on every request.
2. Implement manual expense and category management, including version
   conflicts, deletion and restoration.
3. Add expense lists and summaries by date, category and currency, computed
   only from authorized records.
4. Add child relationship checks and family views after the access and consent
   policies are agreed.

Test authorization and revocation, cross-space isolation, amount and currency
validation, concurrent edits and audit
history. Exercise persistence and migrations on both SQLite and real
PostgreSQL containers according to repository conventions.

## 7. Decisions to discuss

1. What additional visibility rules, if any, are needed for individual
   expenses or child-specific data?
2. How are child-owned expenses and guardian access handled when a child
   becomes an adult or a family link ends?
3. What happens to existing expenses when a category is removed?
4. Which currencies are supported, and how should refunds or corrections be
   represented?
5. What retention and permanent deletion rules apply to expense and audit data?
