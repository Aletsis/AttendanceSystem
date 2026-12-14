using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using FluentAssertions;
using PrimEnumeration = AttendanceSystem.Domain.Primitives.Enumeration;

namespace AttendanceSystem.Domain.UnitTests.Primitives;

public class EnumerationTests
{
    private sealed class TestEnumA : PrimEnumeration
    {
        public static readonly TestEnumA First = new(1, "First");
        public static readonly TestEnumA Second = new(2, "Second");

        private TestEnumA() { }
        private TestEnumA(int id, string name) : base(id, name) { }

        public static TestEnumA CreateDefault() => new();
    }

    private sealed class TestEnumB : PrimEnumeration
    {
        public static readonly TestEnumB First = new(1, "First");
        private TestEnumB(int id, string name) : base(id, name) { }
    }

    [Fact]
    public void GetAll_ShouldReturnAllStaticFieldsOfEnumeration()
    {
        var all = PrimEnumeration.GetAll<TestEnumA>().ToList();
        all.Should().BeEquivalentTo(new[] { TestEnumA.First, TestEnumA.Second });
    }

    [Fact]
    public void ToString_ShouldReturnName()
    {
        TestEnumA.First.ToString().Should().Be("First");
        TestEnumA.CreateDefault().Id.Should().Be(0);
    }

    [Fact]
    public void Equals_AndOperators_ShouldWorkForSameDifferentAndNullValues()
    {
        var first = TestEnumA.First;
        var second = TestEnumA.Second;
        TestEnumA? nullA = null;
        TestEnumA? nullB = null;

        first.Equals(TestEnumA.First).Should().BeTrue();
        first.Equals(second).Should().BeFalse();
        first.Equals(TestEnumB.First).Should().BeFalse();
        first.Equals("not-an-enum").Should().BeFalse();
        first.Equals(null).Should().BeFalse();

        first.GetHashCode().Should().Be(1.GetHashCode());

        var firstCopy = TestEnumA.First;
        (nullA == nullB).Should().BeTrue();
        (nullA != nullB).Should().BeFalse();
        (nullA == first).Should().BeFalse();
        (first == nullA).Should().BeFalse();
        (first != nullA).Should().BeTrue();
        (first == firstCopy).Should().BeTrue();
        (first != second).Should().BeTrue();
    }

    [Fact]
    public void CompareTo_AndComparisonOperators_ShouldOrderById()
    {
        TestEnumA.First.CompareTo(TestEnumA.Second).Should().BeNegative();
        TestEnumA.Second.CompareTo(TestEnumA.First).Should().BePositive();
        TestEnumA.First.CompareTo(TestEnumA.First).Should().Be(0);

        var firstCopy = TestEnumA.First;
        (TestEnumA.First < TestEnumA.Second).Should().BeTrue();
        (TestEnumA.Second < TestEnumA.First).Should().BeFalse();
        (TestEnumA.First <= TestEnumA.Second).Should().BeTrue();
        (TestEnumA.First <= firstCopy).Should().BeTrue();
        (TestEnumA.Second > TestEnumA.First).Should().BeTrue();
        (TestEnumA.First > TestEnumA.Second).Should().BeFalse();
        (TestEnumA.Second >= TestEnumA.First).Should().BeTrue();
        (TestEnumA.First >= firstCopy).Should().BeTrue();

        var act = () => TestEnumA.First.CompareTo("invalid");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void DomainException_ShouldSupportInnerExceptionConstructor()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new DomainException("outer", inner);

        ex.Message.Should().Be("outer");
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void AttendanceStatus_FromValue_ShouldReturnAllValidAndThrowOnInvalid()
    {
        AttendanceStatus.FromValue(1).Should().Be(AttendanceStatus.Pending);
        AttendanceStatus.FromValue(2).Should().Be(AttendanceStatus.Validated);
        AttendanceStatus.FromValue(3).Should().Be(AttendanceStatus.Rejected);
        AttendanceStatus.FromValue(4).Should().Be(AttendanceStatus.Duplicate);
        AttendanceStatus.FromValue(5).Should().Be(AttendanceStatus.Processed);
        AttendanceStatus.FromValue(6).Should().Be(AttendanceStatus.Anomalous);

        var act = () => AttendanceStatus.FromValue(99);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void ExternalLogStatus_FromValue_ShouldReturnAllValidAndThrowOnInvalid()
    {
        ExternalLogStatus.FromValue(1).Should().Be(ExternalLogStatus.Pending);
        ExternalLogStatus.FromValue(2).Should().Be(ExternalLogStatus.Transferred);
        ExternalLogStatus.FromValue(3).Should().Be(ExternalLogStatus.Failed);

        var act = () => ExternalLogStatus.FromValue(99);
        act.Should().Throw<DomainException>();
    }
}
