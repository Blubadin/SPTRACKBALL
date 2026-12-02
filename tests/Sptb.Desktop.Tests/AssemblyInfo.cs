using Xunit;

// Loc.Instance (the UI language) and the WPF STA thread are process-wide: run the tests one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
