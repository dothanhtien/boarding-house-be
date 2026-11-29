// Test classes run in parallel: each fixture gets its own database and Redis database on containers shared by the
// whole run (Fixtures/SharedTestInfrastructure), so classes cannot see each other's data.
[assembly: CollectionBehavior(DisableTestParallelization = false)]
