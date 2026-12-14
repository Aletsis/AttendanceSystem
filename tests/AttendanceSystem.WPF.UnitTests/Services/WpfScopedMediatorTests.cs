using AttendanceSystem.WPF.Services;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class WpfScopedMediatorTests
{
    private sealed record SampleQuery(string Input) : IRequest<string>;
    private sealed record SampleCommand(int Value) : IRequest;
    private sealed record SampleNotification(string Text) : INotification;
    private sealed record SampleStreamRequest(int Count) : IStreamRequest<int>;

    private readonly Mock<IMediator> _innerMediatorMock = new();
    private readonly Mock<IServiceScope> _scopeMock = new();
    private readonly WpfOperationScope _operationScope = new();
    private readonly WpfScopedMediator _sut;

    public WpfScopedMediatorTests()
    {
        var scopedProviderMock = new Mock<IServiceProvider>();
        scopedProviderMock.Setup(p => p.GetService(typeof(WpfOperationScope))).Returns(_operationScope);
        scopedProviderMock.Setup(p => p.GetService(typeof(IMediator))).Returns(_innerMediatorMock.Object);

        _scopeMock.SetupGet(s => s.ServiceProvider).Returns(scopedProviderMock.Object);

        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(_scopeMock.Object);

        var rootProviderMock = new Mock<IServiceProvider>();
        rootProviderMock.Setup(p => p.GetService(typeof(IServiceScopeFactory))).Returns(scopeFactoryMock.Object);

        _sut = new WpfScopedMediator(rootProviderMock.Object);
    }

    [Fact]
    public async Task Send_WithResponse_MarksUserScopeDisposesScopeAndReturnsResponse()
    {
        var request = new SampleQuery("hi");
        _innerMediatorMock
            .Setup(m => m.Send(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var result = await _sut.Send(request);

        result.Should().Be("ok");
        _operationScope.RequestedByUser.Should().BeTrue();
        _scopeMock.Verify(s => s.Dispose(), Times.Once);
    }

    [Fact]
    public async Task Send_WithoutResponse_DelegatesAndDisposesScope()
    {
        var command = new SampleCommand(7);
        _innerMediatorMock
            .Setup(m => m.Send(command, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await _sut.Send(command);

        _operationScope.RequestedByUser.Should().BeTrue();
        _innerMediatorMock.Verify(m => m.Send(command, It.IsAny<CancellationToken>()), Times.Once);
        _scopeMock.Verify(s => s.Dispose(), Times.Once);
    }

    [Fact]
    public async Task Send_ObjectOverload_DelegatesAndReturnsResult()
    {
        object request = new SampleQuery("obj");
        _innerMediatorMock
            .Setup(m => m.Send(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync("obj-result");

        var result = await _sut.Send(request);

        result.Should().Be("obj-result");
        _operationScope.RequestedByUser.Should().BeTrue();
        _scopeMock.Verify(s => s.Dispose(), Times.Once);
    }

    [Fact]
    public async Task Publish_GenericAndObjectOverloads_DelegateAndDisposeScope()
    {
        var notification = new SampleNotification("n1");
        object objNotification = new SampleNotification("n2");

        await _sut.Publish(notification);
        await _sut.Publish(objNotification);

        _innerMediatorMock.Verify(m => m.Publish(notification, It.IsAny<CancellationToken>()), Times.Once);
        _innerMediatorMock.Verify(m => m.Publish(objNotification, It.IsAny<CancellationToken>()), Times.Once);
        _scopeMock.Verify(s => s.Dispose(), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateStream_GenericAndObjectOverloads_YieldItemsAndDisposeScope()
    {
        var streamReq = new SampleStreamRequest(2);
        _innerMediatorMock
            .Setup(m => m.CreateStream(streamReq, It.IsAny<CancellationToken>()))
            .Returns(YieldInts());
        _innerMediatorMock
            .Setup(m => m.CreateStream((object)streamReq, It.IsAny<CancellationToken>()))
            .Returns(YieldObjects());

        var ints = new List<int>();
        await foreach (var item in _sut.CreateStream(streamReq))
            ints.Add(item);

        var objs = new List<object?>();
        await foreach (var item in _sut.CreateStream((object)streamReq))
            objs.Add(item);

        ints.Should().Equal(1, 2);
        objs.Should().Equal("a", "b");
        _scopeMock.Verify(s => s.Dispose(), Times.Exactly(2));
    }

    private static async IAsyncEnumerable<int> YieldInts()
    {
        yield return 1;
        await Task.Yield();
        yield return 2;
    }

    private static async IAsyncEnumerable<object?> YieldObjects()
    {
        yield return "a";
        await Task.Yield();
        yield return "b";
    }
}
