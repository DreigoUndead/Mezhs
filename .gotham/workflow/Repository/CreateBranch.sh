set -euo pipefail

project=$(cd "$1" && pwd -P)
branch=$2
base=$3
default_script=$4

if [[ "$default_script" == https://* || "$default_script" == http://* ]]; then
    script=$(curl -fsSL "$default_script")
else
    script=$(cat "$default_script")
fi

worktree=$(bash -s -- "$project" "$branch" "$base" <<< "$script")
source="$project/chatgpt-auth.json"
destination="$worktree/chatgpt-auth.json"

if [[ -f "$source" ]]; then
    git -C "$worktree" check-ignore -q -- chatgpt-auth.json
    if [[ ! -e "$destination" && ! -L "$destination" ]]; then
        MSYS=winsymlinks:nativestrict ln -s "$source" "$destination"
    fi
    [[ -L "$destination" && "$destination" -ef "$source" ]]
fi

printf '%s\n' "$worktree"
