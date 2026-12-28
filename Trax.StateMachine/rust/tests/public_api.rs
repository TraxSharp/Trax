// The crate's public surface is a committed file, tests/public-api.txt, so a change to it shows in review as the C#
// packages' PublicApi baselines and the npm package's exports snapshot do.

#[path = "support/surface.rs"]
mod surface;

#[test]
fn the_public_surface_is_the_committed_one() {
    surface::check_snapshot(env!("CARGO_MANIFEST_DIR"), "tests/public-api.txt", "trax-state-machine");
}

// A surface that differs from its snapshot fails with the whole difference, as a patch `git apply` takes from the
// repository's root, not only the first line that differs: a run in a container cannot write the snapshot back.
#[test]
fn a_mismatch_prints_the_whole_difference_as_a_patch() {
    // A run that writes the snapshots would write the planted one too.
    if std::env::var_os("TRAX_UPDATE_PUBLIC_API").is_some() {
        return;
    }
    let crate_dir = env!("CARGO_MANIFEST_DIR");
    let committed = std::fs::read_to_string(format!("{crate_dir}/tests/public-api.txt")).unwrap();
    // Two lines apart, so a report of the first difference alone leaves the second out.
    let mut lines: Vec<String> = committed.lines().map(str::to_owned).collect();
    let (first, second) = (5, lines.len() - 3);
    lines[first].push_str(" // planted");
    lines[second].push_str(" // planted too");
    let planted = std::env::temp_dir().join(format!("trax-public-api-{}.txt", std::process::id()));
    std::fs::write(&planted, lines.join("\n") + "\n").unwrap();

    let failed = surface::mismatch(crate_dir, planted.to_str().unwrap(), "trax-state-machine");
    let _ = std::fs::remove_file(&planted);

    let message = failed.expect("a planted snapshot passed");
    let patch = message
        .split_once("--- public-api patch ---\n")
        .and_then(|(_, rest)| rest.split_once("--- end of patch ---"))
        .map(|(patch, _)| patch)
        .expect("no patch between the markers");
    assert!(
        patch.contains(&format!("-{} // planted\n", committed.lines().nth(first).unwrap())),
        "{patch}"
    );
    assert!(
        patch.contains(&format!("-{} // planted too\n", committed.lines().nth(second).unwrap())),
        "{patch}"
    );
    assert!(
        patch.contains(&format!("+{}\n", committed.lines().nth(second).unwrap())),
        "{patch}"
    );
}

#[test]
fn a_patch_is_a_unified_diff_with_three_lines_of_context() {
    let old = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
    let new = "a\nb\nc\nd\nE\nf\ng\nh\ni\nj\nk\n";

    assert_eq!(
        surface::patch("Trax.StateMachine/rust/tests/public-api.txt", old, new),
        "--- a/Trax.StateMachine/rust/tests/public-api.txt\n+++ b/Trax.StateMachine/rust/tests/public-api.txt\n\
         @@ -2,9 +2,10 @@\n b\n c\n d\n-e\n+E\n f\n g\n h\n i\n j\n+k\n"
    );
}
