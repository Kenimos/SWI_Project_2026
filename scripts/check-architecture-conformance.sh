#!/usr/bin/env bash
# Architecture conformance rule (ADR-006, docs/architecture-and-decisions.md):
# lifecycle state of Reservation and ParkingSpot is assigned only in ReservationService.
# Scans all application code in backend/ (migrations and build output excluded).
set -euo pipefail

cd "$(dirname "$0")/.."

# Matches `reservation.State = ...` / `spot.State = ...` (member assignment on an entity
# instance), not `==`/`!=` comparisons and not DTO object initializers in Contracts/.
pattern='[A-Za-z_][A-Za-z0-9_]*\.State[[:space:]]*=([^=]|$)'
expected='backend/Services/ReservationService.cs'

matches=$(grep -rlE "$pattern" backend --include='*.cs' \
  --exclude-dir=Migrations --exclude-dir=bin --exclude-dir=obj | sort || true)

violations=$(printf '%s\n' "$matches" | grep -vx "$expected" | sed '/^$/d' || true)

# A bare `State = ...` (no instance prefix) is an assignment inside the entity itself,
# e.g. a property setter that changes lifecycle state behind the service's back.
# Contracts/ is excluded: there `State = state` initializes result DTOs, not entities.
# Property declarations (`State { get; set; } = ...`) do not match the pattern.
bare_pattern='(^|[^.A-Za-z0-9_])State[[:space:]]*=([^=>]|$)'
bare=$(grep -rlE "$bare_pattern" backend --include='*.cs' \
  --exclude-dir=Migrations --exclude-dir=Contracts --exclude-dir=bin --exclude-dir=obj | sort || true)
bare_violations=$(printf '%s\n' "$bare" | grep -vx "$expected" | sed '/^$/d' || true)
violations=$(printf '%s\n%s\n' "$violations" "$bare_violations" | sed '/^$/d' | sort -u || true)

if [[ -n "$violations" ]]; then
  printf 'State assignment found outside ReservationService:\n%s\n' "$violations" >&2
  exit 1
fi

if ! printf '%s\n' "$matches" | grep -qx "$expected"; then
  printf 'Expected state transitions in %s were not found.\n' "$expected" >&2
  exit 1
fi

printf 'Architecture conformance passed: lifecycle state assignments are owned by ReservationService.\n'
