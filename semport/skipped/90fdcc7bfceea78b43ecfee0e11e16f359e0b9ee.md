# Trim vendored testify to used assertions (#1016)

Upstream commit `90fdcc7bfceea78b43ecfee0e11e16f359e0b9ee`

Author Anton Medvedev

Committed 2026-11-24T15:00:00+01:00

## Changed paths

- `internal/testify/assert/assertion_compare.go`
- `internal/testify/assert/assertion_compare_test.go`
- `internal/testify/assert/assertion_format.go`
- `internal/testify/assert/assertion_format.go.tmpl`
- `internal/testify/assert/assertion_forward.go`
- `internal/testify/assert/assertion_forward.go.tmpl`
- `internal/testify/assert/assertion_order.go`
- `internal/testify/assert/assertion_order_test.go`
- `internal/testify/assert/assertions.go`
- `internal/testify/assert/assertions_test.go`
- `internal/testify/assert/doc.go`
- `internal/testify/assert/errors.go`
- `internal/testify/assert/forward_assertions.go`
- `internal/testify/assert/forward_assertions_test.go`
- `internal/testify/assert/helpers_test.go`
- `internal/testify/assert/http_assertions.go`
- `internal/testify/assert/http_assertions_test.go`
- `internal/testify/assert/internal/unsafetests/doc.go`
- `internal/testify/assert/internal/unsafetests/unsafetests_test.go`
- `internal/testify/caller_test.go`
- `internal/testify/require/doc.go`
- `internal/testify/require/forward_requirements.go`
- `internal/testify/require/forward_requirements_test.go`
- `internal/testify/require/require.go`
- `internal/testify/require/require.go.tmpl`
- `internal/testify/require/require_forward.go`
- `internal/testify/require/require_forward.go.tmpl`
- `internal/testify/require/requirements.go`
- `internal/testify/require/requirements_test.go`
- `test/time/time_test.go`

## Review

All changed files belong to the vendored internal/testify Go assertion support package. Expr.NET uses xUnit and ships no Go support package. The traceability generator already assigns that package to upstream support, and regenerating against the new target will pick up its changed inventory.
