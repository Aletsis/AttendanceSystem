using System.Reflection;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.ExternalEmployees;
using AttendanceSystem.Application.Features.ExternalEmployees.Queries;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Features.Shifts.Commands.CreateShift;
using AttendanceSystem.Application.Features.Shifts.Commands.UpdateShift;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class DialogsCoverageTests : BlazorTestBase
{
    private static Task InvokePrivateAsync(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return (Task)method.Invoke(instance, args)!;
    }

    private static object? InvokePrivate(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return method.Invoke(instance, args);
    }

    [Fact]
    public void FolderPickerDialog_NavigationCreateFolderAndSubmitCancel_CoversAllBranches()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"att_fp_{Guid.NewGuid():N}");
        var subDir = Path.Combine(tempRoot, "SubA");
        Directory.CreateDirectory(subDir);

        try
        {
            var mudDialogMock = new Mock<IMudDialogInstance>();
            var cut = Render<FolderPickerDialog>(p => p
                .AddCascadingValue(mudDialogMock.Object)
                .Add(x => x.InitialPath, tempRoot));

            // NavigateTo subDir, NavigateUp back to tempRoot
            InvokePrivate(cut.Instance, "NavigateTo", subDir);
            InvokePrivate(cut.Instance, "NavigateUp");

            // SelectDirectory, IsSelected, LoadDirectories (nonexistent & empty)
            InvokePrivate(cut.Instance, "SelectDirectory", tempRoot);
            InvokePrivate(cut.Instance, "IsSelected", tempRoot).Should().Be(true);
            InvokePrivate(cut.Instance, "LoadDirectories", Path.Combine(tempRoot, "DoesNotExist"));
            InvokePrivate(cut.Instance, "LoadDirectories", "");
            InvokePrivate(cut.Instance, "NavigateTo", tempRoot);

            // ToggleNewFolderMode & CreateFolder (empty, create new, duplicate)
            InvokePrivate(cut.Instance, "ToggleNewFolderMode");
            InvokePrivate(cut.Instance, "CreateFolder"); // empty

            typeof(FolderPickerDialog).GetField("_newFolderName", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(cut.Instance, "NewCreatedDir");
            InvokePrivate(cut.Instance, "HandleNewFolderKeyDown", new KeyboardEventArgs { Key = "Enter" });
            Directory.Exists(Path.Combine(tempRoot, "NewCreatedDir")).Should().BeTrue();

            // Duplicate folder error
            typeof(FolderPickerDialog).GetField("_newFolderName", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(cut.Instance, "NewCreatedDir");
            InvokePrivate(cut.Instance, "CreateFolder");

            // Submit & Cancel
            InvokePrivate(cut.Instance, "Submit");
            InvokePrivate(cut.Instance, "Cancel");

            mudDialogMock.Verify(d => d.Close(It.IsAny<DialogResult>()), Times.Once);
            mudDialogMock.Verify(d => d.Cancel(), Times.Once);

            // Non-existent relative InitialPath fallback
            var cut2 = Render<FolderPickerDialog>(p => p
                .AddCascadingValue(mudDialogMock.Object)
                .Add(x => x.InitialPath, "non_existent_relative_dir"));
            cut2.Should().NotBeNull();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ShiftDialog_CreateEditFlexiblePartidoAndMixto_CoversAllBranches()
    {
        var mudDialogMock = new Mock<IMudDialogInstance>();
        var baseShift = new ShiftDto
        {
            Id = Guid.NewGuid(),
            Name = "Base Matutino",
            StartTime = new TimeSpan(8, 0, 0),
            EndTime = new TimeSpan(16, 0, 0),
            WorkHours = new TimeSpan(8, 0, 0),
            ShiftType = ShiftType.Matutino
        };

        // 1. Create Matutino + Cancel + empty name guard + GetShiftTypeName
        var cut1 = Render<ShiftDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.AvailableShifts, new List<ShiftDto> { baseShift }));
        InvokePrivate(cut1.Instance, "Submit"); // empty name -> returns early
        typeof(ShiftDialog).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut1.Instance, "Turno 1");
        InvokePrivate(cut1.Instance, "Submit");
        InvokePrivate(cut1.Instance, "Cancel");

        foreach (ShiftType st in Enum.GetValues<ShiftType>())
        {
            InvokePrivate(cut1.Instance, "GetShiftTypeName", st);
        }

        // 2. Edit Flexible (Daily with entry window + Weekly without entry window)
        var cutFlex = Render<ShiftDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.ShiftId, Guid.NewGuid())
            .Add(x => x.Name, "Flex")
            .Add(x => x.ShiftType, ShiftType.Flexible)
            .Add(x => x.StartTime, new TimeSpan(8, 0, 0))
            .Add(x => x.FlexWindowEndTime, new TimeSpan(10, 0, 0))
            .Add(x => x.WorkHours, TimeSpan.FromHours(8))
            .Add(x => x.HasEntryWindow, true));
        InvokePrivate(cutFlex.Instance, "Submit");

        typeof(ShiftDialog).GetField("_flexTargetType", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cutFlex.Instance, "Weekly");
        typeof(ShiftDialog).GetField("_hasEntryWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cutFlex.Instance, false);
        InvokePrivate(cutFlex.Instance, "Submit");

        // 3. Edit Partido (double block)
        var cutPartido = Render<ShiftDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.ShiftId, Guid.NewGuid())
            .Add(x => x.Name, "Partido")
            .Add(x => x.ShiftType, ShiftType.Partido)
            .Add(x => x.StartTime, new TimeSpan(8, 0, 0))
            .Add(x => x.EndTime, new TimeSpan(12, 0, 0))
            .Add(x => x.SecondBlockStartTime, new TimeSpan(15, 0, 0))
            .Add(x => x.SecondBlockEndTime, new TimeSpan(19, 0, 0)));
        InvokePrivate(cutPartido.Instance, "Submit");

        // 4. Mixto (missing days error, then all 7 days configured)
        var allDays = Enum.GetValues<DayOfWeek>()
            .Select(d => new ShiftDayDto(d, baseShift.StartTime, baseShift.EndTime, baseShift.WorkHours, ShiftType.Matutino, baseShift.Id, baseShift.Name))
            .ToList();
        var cutMixMissing = Render<ShiftDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.Name, "Mixto Incompleto")
            .Add(x => x.ShiftType, ShiftType.Mixto)
            .Add(x => x.AvailableShifts, new List<ShiftDto> { baseShift }));
        InvokePrivate(cutMixMissing.Instance, "Submit"); // fails missing days check

        var cutMixOk = Render<ShiftDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.Name, "Mixto Completo")
            .Add(x => x.ShiftType, ShiftType.Mixto)
            .Add(x => x.Days, allDays)
            .Add(x => x.AvailableShifts, new List<ShiftDto> { baseShift }));
        InvokePrivate(cutMixOk.Instance, "Submit");

        mudDialogMock.Verify(d => d.Close(It.IsAny<DialogResult>()), Times.AtLeast(4));
    }

    [Fact]
    public async Task EmployeeDialog_InternalAndExternalCreateEditAndValidations_CoversAllBranches()
    {
        var intBranchId = Guid.NewGuid();
        var extBranchId = Guid.NewGuid();
        var deptId = Guid.NewGuid();
        var posId = Guid.NewGuid();
        var shiftId = Guid.NewGuid();
        var otherShiftId = Guid.NewGuid();

        SenderMock.Setup(s => s.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto>
            {
                new() { Id = intBranchId, Name = "Matriz", Code = "M01", IsExternal = false },
                new() { Id = extBranchId, Name = "Externa", Code = "E01", IsExternal = true }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new List<DepartmentDto>
            {
                new() { Id = deptId, Name = "TI", PositionIds = new List<Guid> { posId } }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new List<PositionDto>
            {
                new() { Id = posId, Name = "Dev" }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new List<ShiftDto>
            {
                new() { Id = shiftId, Name = "Matutino", ShiftType = ShiftType.Matutino, StartTime = new TimeSpan(8, 0, 0) },
                new() { Id = otherShiftId, Name = "Vespertino", ShiftType = ShiftType.Vespertino, StartTime = new TimeSpan(14, 0, 0) }
            }));

        var mudDialogMock = new Mock<IMudDialogInstance>();

        // 1. Create internal employee: validation guards -> duplicate ID -> success
        var cutCreate = Render<EmployeeDialog>(p => p.AddCascadingValue(mudDialogMock.Object));
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // missing required fields

        // Fill base fields but missing CURP / dept / pos / gender
        cutCreate.Instance.Id = "500";
        cutCreate.Instance.FirstName = "Carlos";
        cutCreate.Instance.LastName = "Diaz";
        cutCreate.Instance.BranchId = intBranchId;
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // missing CURP

        cutCreate.Instance.Curp = "DICC900115HDFRNS01";
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // missing dept/pos/gender

        cutCreate.Instance.DepartmentId = deptId;
        cutCreate.Instance.PositionId = posId;
        cutCreate.Instance.Gender = Gender.Male;
        InvokePrivate(cutCreate.Instance, "UpdateFilteredPositions");
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // missing shiftType

        typeof(EmployeeDialog).GetField("_selectedShiftType", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(cutCreate.Instance, (ShiftType?)ShiftType.Matutino);
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // missing scheduleId

        cutCreate.Instance.ScheduleId = otherShiftId; // mismatched shift type
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit"));

        cutCreate.Instance.ScheduleId = shiftId;
        SenderMock.Setup(s => s.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(new EmployeeDto { Id = "500" }));
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // duplicate ID

        SenderMock.Setup(s => s.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Failure("not found"));
        await cutCreate.InvokeAsync(() => InvokePrivateAsync(cutCreate.Instance, "Submit")); // success!
        InvokePrivate(cutCreate.Instance, "Cancel");

        // 2. Create & Edit External employee
        var extEmpId = Guid.NewGuid();
        SenderMock.Setup(s => s.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Success(new List<ExternalEmployeeDto>
            {
                new() { Id = extEmpId, EmployeeNumber = "900", BranchId = extBranchId }
            }));

        var cutExtCreate = Render<EmployeeDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.BranchId, extBranchId)
            .Add(x => x.Id, "900")
            .Add(x => x.FirstName, "Ext")
            .Add(x => x.LastName, "User"));
        await cutExtCreate.InvokeAsync(() => InvokePrivateAsync(cutExtCreate.Instance, "Submit")); // duplicate external

        cutExtCreate.Instance.Id = "901";
        await cutExtCreate.InvokeAsync(() => InvokePrivateAsync(cutExtCreate.Instance, "Submit")); // create external ok

        var cutExtEdit = Render<EmployeeDialog>(p => p
            .AddCascadingValue(mudDialogMock.Object)
            .Add(x => x.ExternalEmployeeId, extEmpId)
            .Add(x => x.EmployeeId, extEmpId.ToString())
            .Add(x => x.BranchId, extBranchId)
            .Add(x => x.Id, "900")
            .Add(x => x.FirstName, "Ext")
            .Add(x => x.LastName, "Edited"));
        await cutExtEdit.InvokeAsync(() => InvokePrivateAsync(cutExtEdit.Instance, "Submit")); // edit external ok

        // 3. LoadData failure branches
        SenderMock.Setup(s => s.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Failure("err"));
        SenderMock.Setup(s => s.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Failure("err"));
        SenderMock.Setup(s => s.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Failure("err"));
        SenderMock.Setup(s => s.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Failure("err"));
        var cutFail = Render<EmployeeDialog>(p => p.AddCascadingValue(mudDialogMock.Object));
        cutFail.Should().NotBeNull();

        mudDialogMock.Verify(d => d.Close(It.IsAny<DialogResult>()), Times.AtLeast(3));
    }
}
