using Xunit;

// Timing and retained-memory observations require independent session lifecycles.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
