# Ticket list: query performance

How `GET /api/tickets` behaves with volume, and why each index exists.

## Method

- A separate, throwaway PostgreSQL 18 cluster, filled with invented data: 100,000 tickets spread over
  two years, 2,000 requesters and 20 agents. About 70 % of the tickets are `Closed`.
- The API itself ran against it, so the statements are the ones EF Core sends. Plans and durations
  were captured with `auto_explain` (`log_analyze`, `log_buffers`).
- Each request was sent three times and the third was recorded, so the data was already cached.
  These are times inside the database on one Windows development machine. They compare the two sets
  of indexes; they are not a latency promise.

Every request runs two statements: the count for `totalCount` and the page itself. Both start from
the tickets the user can see and apply the same filters.

## Results

Milliseconds, before and after the `AddTicketListIndexes` migration.

| Request | Rows matched | Count before | Count after | Page before | Page after |
|---|---:|---:|---:|---:|---:|
| Whole queue, default order | 100,000 | 11.1 | 9.6 | 72.3 | 0.22 |
| `assignment=Mine` | 4,672 | 0.5 | 0.7 | 2.2 | 0.16 |
| `assignment=Unassigned` | 6,346 | 1.1 | 0.7 | 10.9 | 0.17 |
| `status=Open&priority=High` | 1,680 | 11.7 | 9.2 | 12.7 | 0.32 |
| `search=projector` (rare word) | 209 | 96.9 | 0.87 | 100.7 | 2.2 |
| `search=printer` (common word) | 6,700 | 71.5 | 10.2 | 65.6 | 0.42 |
| `search=#54321` | 1 | 59.1 | 0.19 | 72.7 | 0.26 |
| `sort=Priority` | 100,000 | 12.4 | 10.8 | 68.6 | 0.25 |
| `sort=Created` | 100,000 | 11.1 | 10.8 | 0.30 | 0.24 |
| `sort=Number&direction=Asc` | 100,000 | 16.0 | 9.6 | 0.23 | 0.18 |
| Requester, own tickets | 50 | 0.06 | 0.03 | 0.28 | 0.25 |
| Requester, `search=printer` | 4 | 0.14 | 1.7 | 0.15 | 1.5 |

## A typical plan

The page of the whole queue in its default order, which is what support staff open most. Before, the
whole table was read and sorted to keep 20 rows:

```text
Limit  (actual time=64.853..72.059 rows=20)   Buffers: shared hit=2397
  ->  Gather Merge  (Workers Launched: 1)
        ->  Sort  (top-N heapsort)  Sort Key: "UpdatedAt" DESC, "Id" DESC
              ->  Parallel Seq Scan on "Tickets"  (rows=50000 loops=2)
```

After, the index already has that order, so reading stops at the twentieth row:

```text
Limit  (actual time=0.018..0.032 rows=20)   Buffers: shared hit=9
  ->  Index Scan Backward using "IX_Tickets_UpdatedAt_Id" on "Tickets"  (rows=20)
```

The rest of the statement is the same in both: the category join and one primary key lookup in
`AspNetUsers` for each row's requester and assignee names.

A title search after the change, using the trigram index:

```text
Aggregate  (actual time=0.863..0.864 rows=1)   Buffers: shared hit=224
  ->  Bitmap Heap Scan on "Tickets"  (rows=209)
        Recheck Cond: ("Title" ~~* '%projector%')
        ->  Bitmap Index Scan on "IX_Tickets_Title"  (rows=209)
```

## Indexes

| Index | Why |
|---|---|
| `(UpdatedAt, Id)` | New. The default order of the whole queue. `Id` is the tie-breaker of the query. |
| `(RequesterId, UpdatedAt, Id)` | Replaces `(RequesterId, CreatedAt, Id)`: a requester's list is now ordered by update. |
| `(AssigneeId, UpdatedAt, Id)` | Replaces `(AssigneeId)`: serves Mine and Unassigned in order, and still the foreign key. |
| `(Priority, Id)` | New. Without it, sorting by priority reads the whole table. |
| GIN on `Title` with `gin_trgm_ops` | New. Lets `ILIKE '%term%'` use an index. Needs the `pg_trgm` extension. |
| `(CreatedAt, Id)`, `Number` | Unchanged: sorting by creation date and finding a number. |

No index was added for `status` or `category`, which have few distinct values: filtering by status and
priority while walking an ordered index kept the page under a millisecond. The category filter was not
measured on its own.

## What it costs, and what remains

- On this data the indexes of the table take more than 31 MB next to an 18 MB table (measured before
  adding the priority index).
- `UpdatedAt` changes on every change and comment and is now indexed, so PostgreSQL can no longer
  update a ticket row without touching its indexes. For a help desk, reads far outnumber writes.
- Counting a large result still reads an index from end to end (about 10 ms for 100,000 tickets). It
  grows with the table.
- A term of one or two characters gives the trigram index little or nothing to narrow, so expect a
  full read. This case was not measured.
- The dashboard summary and the `resolved` filter came later and were not measured. No index covers
  `ResolvedAt`, so expect them to read the whole table.
- Deep pages use `OFFSET`, which reads and discards the earlier rows. This was not measured.
- A requester's search became slower (0.15 ms to 1.5 ms), because the planner now also consults the
  title index. It is small in absolute terms.
