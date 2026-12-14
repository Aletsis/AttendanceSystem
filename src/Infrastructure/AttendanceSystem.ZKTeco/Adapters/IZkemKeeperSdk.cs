using System.Runtime.InteropServices;

namespace AttendanceSystem.ZKTeco.Adapters;

internal delegate void ZkAttTransactionExHandler(
    string enrollNumber, int isInValid, int attState, int verifyMethod,
    int year, int month, int day, int hour, int minute, int second, int workCode);

/// <summary>
/// Abstracción interna sobre <see cref="zkemkeeper.CZKEMClass"/> para desacoplar la lógica del adaptador
/// y descubrimiento respecto al objeto COM de 32 bits y permitir pruebas unitarias multiplataforma.
/// </summary>
internal interface IZkemKeeperSdk
{
    event ZkAttTransactionExHandler? OnAttTransactionEx;

    bool Connect_Net(string ipAddress, int port);
    void Disconnect();
    void GetLastError(ref int errorCode);
    bool EnableDevice(int machineNumber, bool flag);
    bool ReadAllGLogData(int machineNumber);
    bool SSR_GetGeneralLogData(int machineNumber, out string enrollNumber, out int verifyMode, out int inOutMode,
        out int year, out int month, out int day, out int hour, out int minute, out int second, ref int workCode);
    bool DeleteAttlogBetweenTheDate(int machineNumber, string sTime, string eTime);
    bool RefreshData(int machineNumber);
    bool RegEvent(int machineNumber, int eventMask);
    bool GetSerialNumber(int machineNumber, out string serialNumber);
    bool GetFirmwareVersion(int machineNumber, ref string version);
    bool GetPlatform(int machineNumber, ref string platform);
    bool GetProductCode(int machineNumber, out string productCode);
    bool GetSysOption(int machineNumber, string option, out string value);
    bool GetDeviceStatus(int machineNumber, int status, ref int value);
    bool GetSDKVersion(ref string version);
    bool ReadAllUserID(int machineNumber);
    bool ReadAllTemplate(int machineNumber);
    bool SSR_GetAllUserInfo(int machineNumber, out string enrollNumber, out string name, out string password, out int privilege, out bool enabled);
    bool GetStrCardNumber(out string cardNumber);
    bool SSR_GetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, out string tmpData, out int tmpLength);
    bool GetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, ref string tmpData, ref int tmpLength);
    bool SSR_DeleteEnrollData(int machineNumber, string enrollNumber, int backupNumber);
    bool ClearData(int machineNumber, int dataFlag);
    bool SetDeviceTime2(int machineNumber, int year, int month, int day, int hour, int minute, int second);
    bool GetDeviceTime(int machineNumber, ref int year, ref int month, ref int day, ref int hour, ref int minute, ref int second);
    bool BeginBatchUpdate(int machineNumber, int updateFlag);
    bool BatchUpdate(int machineNumber);
    bool SetStrCardNumber(string cardNumber);
    bool SSR_SetUserInfo(int machineNumber, string enrollNumber, string name, string password, int privilege, bool enabled);
    bool SetUserInfo(int machineNumber, int enrollNumber, string name, string password, int privilege, bool enabled);
    bool SetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, int flag, string tmpData);
    bool SSR_SetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, string tmpData);
    bool SetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, string tmpData);
    bool SetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, string tmpData, int length);
    bool SSR_GetUserInfo(int machineNumber, string enrollNumber, out string name, out string password, out int privilege, out bool enabled);
    bool GetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, out int flag, out string tmpData, out int tmpLength);
    bool GetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, ref string tmpData, ref int tmpLength);
    bool SearchDevice(string commType, string address, out string devBuffer, int devBufferSize);
    void ReleaseComObject();
}

internal sealed class ZkemKeeperSdkAdapter : IZkemKeeperSdk
{
    private readonly zkemkeeper.CZKEMClass _inner;
    private zkemkeeper._IZKEMEvents_OnAttTransactionExEventHandler? _comHandler;
    private ZkAttTransactionExHandler? _managedHandler;

    public ZkemKeeperSdkAdapter()
    {
        _inner = new zkemkeeper.CZKEMClass();
    }

    public event ZkAttTransactionExHandler? OnAttTransactionEx
    {
        add
        {
            if (_managedHandler == null && value != null)
            {
                _comHandler = (e, inv, st, vm, y, mo, d, h, mi, s, wc) =>
                    _managedHandler?.Invoke(e, inv, st, vm, y, mo, d, h, mi, s, wc);
                _inner.OnAttTransactionEx += _comHandler;
            }
            _managedHandler += value;
        }
        remove
        {
            _managedHandler -= value;
            if (_managedHandler == null && _comHandler != null)
            {
                _inner.OnAttTransactionEx -= _comHandler;
                _comHandler = null;
            }
        }
    }

    public bool Connect_Net(string ipAddress, int port) => _inner.Connect_Net(ipAddress, port);
    public void Disconnect() => _inner.Disconnect();
    public void GetLastError(ref int errorCode) => _inner.GetLastError(ref errorCode);
    public bool EnableDevice(int machineNumber, bool flag) => _inner.EnableDevice(machineNumber, flag);
    public bool ReadAllGLogData(int machineNumber) => _inner.ReadAllGLogData(machineNumber);
    public bool SSR_GetGeneralLogData(int machineNumber, out string enrollNumber, out int verifyMode, out int inOutMode,
        out int year, out int month, out int day, out int hour, out int minute, out int second, ref int workCode)
        => _inner.SSR_GetGeneralLogData(machineNumber, out enrollNumber, out verifyMode, out inOutMode,
            out year, out month, out day, out hour, out minute, out second, ref workCode);
    public bool DeleteAttlogBetweenTheDate(int machineNumber, string sTime, string eTime) => _inner.DeleteAttlogBetweenTheDate(machineNumber, sTime, eTime);
    public bool RefreshData(int machineNumber) => _inner.RefreshData(machineNumber);
    public bool RegEvent(int machineNumber, int eventMask) => _inner.RegEvent(machineNumber, eventMask);
    public bool GetSerialNumber(int machineNumber, out string serialNumber) => _inner.GetSerialNumber(machineNumber, out serialNumber);
    public bool GetFirmwareVersion(int machineNumber, ref string version) => _inner.GetFirmwareVersion(machineNumber, ref version);
    public bool GetPlatform(int machineNumber, ref string platform) => _inner.GetPlatform(machineNumber, ref platform);
    public bool GetProductCode(int machineNumber, out string productCode) => _inner.GetProductCode(machineNumber, out productCode);
    public bool GetSysOption(int machineNumber, string option, out string value) => _inner.GetSysOption(machineNumber, option, out value);
    public bool GetDeviceStatus(int machineNumber, int status, ref int value) => _inner.GetDeviceStatus(machineNumber, status, ref value);
    public bool GetSDKVersion(ref string version) => _inner.GetSDKVersion(ref version);
    public bool ReadAllUserID(int machineNumber) => _inner.ReadAllUserID(machineNumber);
    public bool ReadAllTemplate(int machineNumber) => _inner.ReadAllTemplate(machineNumber);
    public bool SSR_GetAllUserInfo(int machineNumber, out string enrollNumber, out string name, out string password, out int privilege, out bool enabled)
        => _inner.SSR_GetAllUserInfo(machineNumber, out enrollNumber, out name, out password, out privilege, out enabled);
    public bool GetStrCardNumber(out string cardNumber) => _inner.GetStrCardNumber(out cardNumber);
    public bool SSR_GetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, out string tmpData, out int tmpLength)
        => _inner.SSR_GetUserTmpStr(machineNumber, enrollNumber, fingerIndex, out tmpData, out tmpLength);
    public bool GetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, ref string tmpData, ref int tmpLength)
        => _inner.GetUserFaceStr(machineNumber, enrollNumber, faceIndex, ref tmpData, ref tmpLength);
    public bool SSR_DeleteEnrollData(int machineNumber, string enrollNumber, int backupNumber)
        => _inner.SSR_DeleteEnrollData(machineNumber, enrollNumber, backupNumber);
    public bool ClearData(int machineNumber, int dataFlag) => _inner.ClearData(machineNumber, dataFlag);
    public bool SetDeviceTime2(int machineNumber, int year, int month, int day, int hour, int minute, int second)
        => _inner.SetDeviceTime2(machineNumber, year, month, day, hour, minute, second);
    public bool GetDeviceTime(int machineNumber, ref int year, ref int month, ref int day, ref int hour, ref int minute, ref int second)
        => _inner.GetDeviceTime(machineNumber, ref year, ref month, ref day, ref hour, ref minute, ref second);
    public bool BeginBatchUpdate(int machineNumber, int updateFlag) => _inner.BeginBatchUpdate(machineNumber, updateFlag);
    public bool BatchUpdate(int machineNumber) => _inner.BatchUpdate(machineNumber);
    public bool SetStrCardNumber(string cardNumber) => _inner.SetStrCardNumber(cardNumber);
    public bool SSR_SetUserInfo(int machineNumber, string enrollNumber, string name, string password, int privilege, bool enabled)
        => _inner.SSR_SetUserInfo(machineNumber, enrollNumber, name, password, privilege, enabled);
    public bool SetUserInfo(int machineNumber, int enrollNumber, string name, string password, int privilege, bool enabled)
        => _inner.SetUserInfo(machineNumber, enrollNumber, name, password, privilege, enabled);
    public bool SetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, int flag, string tmpData)
        => _inner.SetUserTmpExStr(machineNumber, enrollNumber, fingerIndex, flag, tmpData);
    public bool SSR_SetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, string tmpData)
        => _inner.SSR_SetUserTmpStr(machineNumber, enrollNumber, fingerIndex, tmpData);
    public bool SetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, string tmpData)
        => _inner.SetUserTmpStr(machineNumber, enrollNumber, fingerIndex, tmpData);
    public bool SetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, string tmpData, int length)
        => _inner.SetUserFaceStr(machineNumber, enrollNumber, faceIndex, tmpData, length);
    public bool SSR_GetUserInfo(int machineNumber, string enrollNumber, out string name, out string password, out int privilege, out bool enabled)
        => _inner.SSR_GetUserInfo(machineNumber, enrollNumber, out name, out password, out privilege, out enabled);
    public bool GetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, out int flag, out string tmpData, out int tmpLength)
        => _inner.GetUserTmpExStr(machineNumber, enrollNumber, fingerIndex, out flag, out tmpData, out tmpLength);
    public bool GetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, ref string tmpData, ref int tmpLength)
        => _inner.GetUserTmpStr(machineNumber, enrollNumber, fingerIndex, ref tmpData, ref tmpLength);
    public bool SearchDevice(string commType, string address, out string devBuffer, int devBufferSize)
        => _inner.SearchDevice(commType, address, out devBuffer, devBufferSize);

    public void ReleaseComObject()
    {
        if (OperatingSystem.IsWindows() && Marshal.IsComObject(_inner))
        {
            Marshal.FinalReleaseComObject(_inner);
        }
    }
}
