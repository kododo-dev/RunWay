using Kododo.RunWay.SqlServer.Tests.Fixtures;
using Kododo.RunWay.Storage.Tests;
using Xunit;

namespace Kododo.RunWay.SqlServer.Tests;

[Collection("SqlServer")]
public sealed class MigrationTests(SqlServerFixture fixture)
    : MigrationTestsBase<SqlServerFixture>(fixture);
