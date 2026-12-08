set -euo pipefail

project=$(cd "$1" && pwd -P)
branch=$2
default_script=$3

git -C "$project" check-ref-format "refs/heads/$branch"
[[ "$branch" != main ]]

worktree="$project/.gotham/worktrees/$branch"
credential="$worktree/chatgpt-auth.json"

if [[ -e "$worktree" ]]; then
    [[ ! -L "$worktree" ]]
    [[ "$(git -C "$worktree" symbolic-ref --short HEAD)" == "$branch" ]]
    [[ "$(git -C "$worktree" rev-parse --show-prefix)" == '' ]]
    [[ "$(git -C "$worktree" rev-parse --path-format=absolute --git-common-dir)" == \
       "$(git -C "$project" rev-parse --path-format=absolute --git-common-dir)" ]]
    if [[ -L "$credential" ]]; then
        git -C "$worktree" check-ignore -q -- chatgpt-auth.json
        unlink "$credential"
    elif [[ -e "$credential" ]]; then
        echo 'Credential is not a symbolic link.' >&2
        exit 1
    fi
fi

if [[ "$default_script" == https://* || "$default_script" == http://* ]]; then
    script=$(curl -fsSL "$default_script")
else
    script=$(cat "$default_script")
fi

bash -s -- "$project" "$branch" <<< "$script"
