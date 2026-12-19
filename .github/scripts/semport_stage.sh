#!/usr/bin/env bash
set -euo pipefail

upstream=inspiration/expr
ledger=semport/ledger.tsv

clear_scratch() {
  rm -f -- .ai/semport_{next.tsv,upstream.md,decision.md,skip_review.md,plan_finalized.md,implementation.md,validation.md,review.md,final_review.md,wedge.md}
}

require_clean_index() {
  git diff --cached --quiet || {
    echo 'semport: expected an empty Git index' >&2
    exit 1
  }
}

require_clean_worktree() {
  if [[ -n "$(git status --porcelain --untracked-files=all)" ]]; then
    echo 'semport: expected a clean worktree' >&2
    exit 1
  fi
}

verify_ledger() {
  .github/scripts/semport_guard.py --base HEAD
}

fetch() {
  require_clean_worktree
  mkdir -p .ai
  clear_scratch
  if [[ ! -e "$upstream/.git" ]]; then
    git clone https://github.com/expr-lang/expr.git "$upstream"
  fi

  row=$(python3 semport/ledger.py next)
  if [[ "$row" == CAUGHT_UP ]]; then
    git -C "$upstream" fetch origin master
    python3 semport/ledger.py discover --upstream "$upstream" --revision origin/master
    if ! git diff --quiet -- "$ledger"; then
      verify_ledger
      git add -- "$ledger"
      git commit -m 'semport: discover upstream Expr commits'
    fi
    row=$(python3 semport/ledger.py next)
  fi

  if [[ "$row" != CAUGHT_UP ]]; then
    IFS=$'\t' read -r _ sha _ <<< "$row"
    if ! git -C "$upstream" cat-file -e "$sha^{commit}"; then
      git -C "$upstream" fetch origin master
    fi
    git -C "$upstream" show --no-patch --format='%H%n%cI%n%an%n%s' "$sha" > .ai/semport_upstream.md
  fi
  printf '%s\n' "$row" > .ai/semport_next.tsv
}

mode=${1:?usage: semport_stage.sh fetch|acknowledge|implement|wedge}
if [[ "$mode" == fetch ]]; then
  fetch
  exit 0
fi

if [[ "$mode" != wedge ]]; then
  require_clean_index
fi
row=$(python3 semport/ledger.py next)
if [[ "$row" == CAUGHT_UP || "$row" != "$(cat .ai/semport_next.tsv)" ]]; then
  echo 'semport: ledger and selected pending event must match' >&2
  exit 1
fi
IFS=$'\t' read -r _ sha _ <<< "$row"
subject=$(git -C "$upstream" show --no-patch --format='%s' "$sha")

case "$mode" in
  acknowledge)
    [[ $(head -n 1 .ai/semport_skip_review.md) == APPROVED ]]
    evidence="semport/skipped/$sha.md"
    grep -Fq -- "$sha" "$evidence"
    disposition=acknowledged
    ;;
  implement)
    review=.ai/semport_review.md
    if [[ -f .ai/semport_final_review.md ]]; then
      review=.ai/semport_final_review.md
    fi
    [[ $(head -n 1 "$review") == APPROVED ]]
    [[ $(head -n 1 .ai/semport_implementation.md) == DONE ]]
    .github/scripts/semport_scope.sh
    disposition=implemented
    ;;
  wedge)
    [[ -s .ai/semport_wedge.md ]]
    stash='No worktree changes to stash.'
    if [[ -n "$(git status --porcelain --untracked-files=all)" ]]; then
      git stash push --include-untracked -m "semport wedge $sha"
      stash=$(git rev-parse --verify refs/stash)
    fi
    require_clean_worktree
    evidence="semport/wedged/$sha.md"
    {
      printf '# %s\n\nUpstream commit `%s`\n\n' "$subject" "$sha"
      git -C "$upstream" show --no-patch --format='Author %an%n%nCommitted %cI' "$sha"
      printf '\nRecovery stash: %s\n\n' "$stash"
      cat .ai/semport_wedge.md
    } > "$evidence"
    disposition=wedged
    ;;
  *)
    echo "semport: unknown stage $mode" >&2
    exit 2
    ;;
esac

python3 semport/ledger.py transition "$sha" "$disposition"
verify_ledger
if [[ "$mode" == implement ]]; then
  git add -A
  git diff --cached --check
  {
    printf 'semport: implement %s - %s\n\n' "${sha:0:12}" "$subject"
    tail -n +2 .ai/semport_implementation.md
  } | git commit -F -
else
  git add -- "$ledger" "$evidence"
  git diff --cached --check
  git commit -m "semport: $mode ${sha:0:12} - $subject"
fi
clear_scratch
