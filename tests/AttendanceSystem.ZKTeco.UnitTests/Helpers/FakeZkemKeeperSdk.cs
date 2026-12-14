using AttendanceSystem.ZKTeco.Adapters;

namespace AttendanceSystem.ZKTeco.UnitTests.Helpers;

internal sealed class FakeZkemKeeperSdk : IZkemKeeperSdk
{
    public event ZkAttTransactionExHandler? OnAttTransactionEx;

    public bool ConnectResult { get; set; } = true;
    public int LastError { get; set; } = -1;
    public bool ReadAllGLogResult { get; set; } = true;
    public Queue<(string userId, int verify, int inOut, int y, int mo, int d, int h, int mi, int s, int wc)> Logs { get; } = new();
    public bool DeleteAttlogResult { get; set; } = true;
    public bool RegEventResult { get; set; } = true;
    public string SerialNumber { get; set; } = "SN-TEST-001";
    public string FirmwareVersion { get; set; } = "Ver 6.60";
    public string Platform { get; set; } = "ZMM220_TFT";
    public string ProductCode { get; set; } = "iClock980";
    public string SdkVersion { get; set; } = "6.3.1";
    public bool ThrowOnGetSdkVersion { get; set; }
    public Dictionary<string, string> SysOptions { get; } = new();
    public Dictionary<int, int> DeviceStatus { get; } = new();
    public Queue<(string id, string name, string pwd, int priv, bool enabled, string card, Dictionary<int, string> fps, string face)> Users { get; } = new();
    public Dictionary<string, (string name, string pwd, int priv, bool enabled, string card, Dictionary<int, string> fps, string face)> UsersById { get; } = new();
    public bool DeleteEnrollData12Result { get; set; } = true;
    public bool DeleteEnrollDataDefaultResult { get; set; } = true;
    public bool ThrowOnSingleFingerDelete { get; set; }
    public bool ClearDataResult { get; set; } = true;
    public bool SetDeviceTime2Result { get; set; } = true;
    public bool ThrowOnSetDeviceTime2 { get; set; }
    public bool GetDeviceTimeResult { get; set; } = true;
    public (int y, int mo, int d, int h, int mi, int s) DeviceTime { get; set; } = (2026, 6, 15, 10, 30, 0);
    public bool SsrSetUserInfoResult { get; set; } = true;
    public bool LegacySetUserInfoResult { get; set; } = true;
    public bool SetUserTmpExStrResult { get; set; } = true;
    public bool SsrSetUserTmpStrResult { get; set; } = true;
    public bool LegacySetUserTmpStrResult { get; set; } = true;
    public bool GetUserTmpExStrResult { get; set; } = true;
    public bool SsrGetUserTmpStrResult { get; set; } = true;
    public bool LegacyGetUserTmpStrResult { get; set; } = true;
    public bool ThrowOnSetUser { get; set; }
    public bool ThrowOnDisconnect { get; set; }
    public bool ThrowOnRelease { get; set; }
    public bool SearchDeviceResult { get; set; } = true;
    public string SearchDeviceBuffer { get; set; } = "";

    private string _currentCard = "";
    public int DisconnectCalls { get; private set; }
    public int RefreshDataCalls { get; private set; }
    public int ReleaseCalls { get; private set; }

    public void RaisePunch(string enroll, int isInvalid, int attState, int verify, int y, int mo, int d, int h, int mi, int s, int wc)
        => OnAttTransactionEx?.Invoke(enroll, isInvalid, attState, verify, y, mo, d, h, mi, s, wc);

    public bool Connect_Net(string ipAddress, int port) => ConnectResult;
    public void Disconnect()
    {
        DisconnectCalls++;
        if (ThrowOnDisconnect) throw new InvalidOperationException("disconnect error");
    }
    public void GetLastError(ref int errorCode) => errorCode = LastError;
    public bool EnableDevice(int machineNumber, bool flag) => true;
    public bool ReadAllGLogData(int machineNumber) => ReadAllGLogResult;

    public bool SSR_GetGeneralLogData(int machineNumber, out string enrollNumber, out int verifyMode, out int inOutMode,
        out int year, out int month, out int day, out int hour, out int minute, out int second, ref int workCode)
    {
        if (Logs.Count == 0)
        {
            enrollNumber = ""; verifyMode = inOutMode = year = month = day = hour = minute = second = 0;
            return false;
        }
        var item = Logs.Dequeue();
        enrollNumber = item.userId;
        verifyMode = item.verify;
        inOutMode = item.inOut;
        year = item.y; month = item.mo; day = item.d;
        hour = item.h; minute = item.mi; second = item.s;
        workCode = item.wc;
        return true;
    }

    public bool DeleteAttlogBetweenTheDate(int machineNumber, string sTime, string eTime) => DeleteAttlogResult;
    public bool RefreshData(int machineNumber) { RefreshDataCalls++; return true; }
    public bool RegEvent(int machineNumber, int eventMask) => RegEventResult;
    public bool GetSerialNumber(int machineNumber, out string serialNumber) { serialNumber = SerialNumber; return !string.IsNullOrEmpty(serialNumber); }
    public bool GetFirmwareVersion(int machineNumber, ref string version) { version = FirmwareVersion; return !string.IsNullOrEmpty(version); }
    public bool GetPlatform(int machineNumber, ref string platform) { platform = Platform; return !string.IsNullOrEmpty(platform); }
    public bool GetProductCode(int machineNumber, out string productCode) { productCode = ProductCode; return !string.IsNullOrEmpty(productCode); }

    public bool GetSysOption(int machineNumber, string option, out string value)
    {
        if (SysOptions.TryGetValue(option, out var v)) { value = v; return true; }
        value = "";
        return false;
    }

    public bool GetDeviceStatus(int machineNumber, int status, ref int value)
    {
        if (DeviceStatus.TryGetValue(status, out var v)) { value = v; return true; }
        value = 0;
        return false;
    }

    public bool GetSDKVersion(ref string version)
    {
        if (ThrowOnGetSdkVersion) throw new InvalidOperationException("sdk err");
        version = SdkVersion;
        return !string.IsNullOrEmpty(version);
    }

    public bool ReadAllUserID(int machineNumber) => true;
    public bool ReadAllTemplate(int machineNumber) => true;

    public bool SSR_GetAllUserInfo(int machineNumber, out string enrollNumber, out string name, out string password, out int privilege, out bool enabled)
    {
        if (Users.Count == 0)
        {
            enrollNumber = name = password = ""; privilege = 0; enabled = false;
            return false;
        }
        var u = Users.Dequeue();
        enrollNumber = u.id; name = u.name; password = u.pwd; privilege = u.priv; enabled = u.enabled;
        _currentCard = u.card;
        UsersById[u.id] = (u.name, u.pwd, u.priv, u.enabled, u.card, u.fps, u.face);
        return true;
    }

    public bool GetStrCardNumber(out string cardNumber) { cardNumber = _currentCard; return !string.IsNullOrEmpty(_currentCard); }

    public bool SSR_GetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, out string tmpData, out int tmpLength)
    {
        if (SsrGetUserTmpStrResult && UsersById.TryGetValue(enrollNumber, out var u) && u.fps.TryGetValue(fingerIndex, out var t))
        {
            tmpData = t; tmpLength = t.Length; return true;
        }
        tmpData = ""; tmpLength = 0; return false;
    }

    public bool GetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, ref string tmpData, ref int tmpLength)
    {
        if (UsersById.TryGetValue(enrollNumber, out var u) && !string.IsNullOrEmpty(u.face))
        {
            tmpData = u.face; tmpLength = u.face.Length; return true;
        }
        return false;
    }

    public bool SSR_DeleteEnrollData(int machineNumber, string enrollNumber, int backupNumber)
    {
        if (backupNumber == 12) return DeleteEnrollData12Result;
        if (backupNumber < 10 && ThrowOnSingleFingerDelete) throw new InvalidOperationException("fp err");
        return DeleteEnrollDataDefaultResult;
    }

    public bool ClearData(int machineNumber, int dataFlag) => ClearDataResult;

    public bool SetDeviceTime2(int machineNumber, int year, int month, int day, int hour, int minute, int second)
    {
        if (ThrowOnSetDeviceTime2) throw new InvalidOperationException("not supported");
        return SetDeviceTime2Result;
    }

    public bool GetDeviceTime(int machineNumber, ref int year, ref int month, ref int day, ref int hour, ref int minute, ref int second)
    {
        if (!GetDeviceTimeResult) return false;
        (year, month, day, hour, minute, second) = DeviceTime;
        return true;
    }

    public bool BeginBatchUpdate(int machineNumber, int updateFlag)
    {
        if (ThrowOnSetUser) throw new InvalidOperationException("batch err");
        return true;
    }

    public bool BatchUpdate(int machineNumber) => true;
    public bool SetStrCardNumber(string cardNumber) { _currentCard = cardNumber; return true; }
    public bool SSR_SetUserInfo(int machineNumber, string enrollNumber, string name, string password, int privilege, bool enabled) => SsrSetUserInfoResult;
    public bool SetUserInfo(int machineNumber, int enrollNumber, string name, string password, int privilege, bool enabled) => LegacySetUserInfoResult;
    public bool SetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, int flag, string tmpData) => SetUserTmpExStrResult;
    public bool SSR_SetUserTmpStr(int machineNumber, string enrollNumber, int fingerIndex, string tmpData) => SsrSetUserTmpStrResult;
    public bool SetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, string tmpData) => LegacySetUserTmpStrResult;
    public bool SetUserFaceStr(int machineNumber, string enrollNumber, int faceIndex, string tmpData, int length) => true;

    public bool SSR_GetUserInfo(int machineNumber, string enrollNumber, out string name, out string password, out int privilege, out bool enabled)
    {
        if (UsersById.TryGetValue(enrollNumber, out var u))
        {
            name = u.name; password = u.pwd; privilege = u.priv; enabled = u.enabled; _currentCard = u.card;
            return true;
        }
        name = password = ""; privilege = 0; enabled = false;
        return false;
    }

    public bool GetUserTmpExStr(int machineNumber, string enrollNumber, int fingerIndex, out int flag, out string tmpData, out int tmpLength)
    {
        if (GetUserTmpExStrResult && UsersById.TryGetValue(enrollNumber, out var u) && u.fps.TryGetValue(fingerIndex, out var t))
        {
            flag = 1; tmpData = t; tmpLength = t.Length; return true;
        }
        flag = 0; tmpData = ""; tmpLength = 0; return false;
    }

    public bool GetUserTmpStr(int machineNumber, int enrollNumber, int fingerIndex, ref string tmpData, ref int tmpLength)
    {
        if (LegacyGetUserTmpStrResult && UsersById.TryGetValue(enrollNumber.ToString(), out var u) && u.fps.TryGetValue(fingerIndex, out var t))
        {
            tmpData = t; tmpLength = t.Length; return true;
        }
        return false;
    }

    public bool SearchDevice(string commType, string address, out string devBuffer, int devBufferSize)
    {
        devBuffer = SearchDeviceBuffer;
        return SearchDeviceResult;
    }

    public void ReleaseComObject()
    {
        ReleaseCalls++;
        if (ThrowOnRelease) throw new InvalidOperationException("release err");
    }
}
