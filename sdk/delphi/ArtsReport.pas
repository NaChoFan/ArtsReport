unit ArtsReport;

{$IFDEF FPC}
  {$MODE DELPHIUNICODE}
  {$CODEPAGE UTF8}
{$ENDIF}
{$IFNDEF WIN64}
  {$MESSAGE FATAL 'This binding requires a Windows x64 target.'}
{$ENDIF}

interface

uses Windows, SysUtils, Classes;

const
  AR_AOT = 1;
  AR_JIT = 2;
  AR_SCRIPTS = 4;
  AR_DESKTOP = 8;
  AR_PREVIEW = 1;
  AR_DESIGN = 2;
  AR_DESIGN_SAMPLE = 1;
  AR_TRUSTED_SCRIPT = 2;
  AR_REUSE_TRUSTED_HOST = 4;
  AR_PDF = 1;
  AR_HTML = 2;

type
  /// <summary>在兼容 CLR 的浮点环境中调用的报表操作。</summary>
  TArtsReportAction = procedure;

  /// <summary>与 artsreport_runtime.h 对齐。句柄为指针宽度，状态码和容量为 32 位。</summary>
  TArtsReportApi = record
    ar_capabilities: function: Integer; cdecl;
    ar_last_error: function(Buffer: PAnsiChar; Capacity: Integer): Integer; cdecl;
    ar_execute_script: function(Script, Buffer: PAnsiChar; Capacity: Integer): Integer; cdecl;
    ar_dialog: function(Owner: Pointer; Mode: Integer; Path, Items: PAnsiChar; Flags: Integer): Integer; cdecl;
    ar_create: function(out Report: NativeInt): Integer; cdecl;
    ar_load: function(Report: NativeInt; Path: PAnsiChar): Integer; cdecl;
    ar_register_data: function(Report: NativeInt; Name, Rows: PAnsiChar): Integer; cdecl;
    ar_set_parameter: function(Report: NativeInt; Name, Value: PAnsiChar): Integer; cdecl;
    ar_set_host_key: function(Report: NativeInt; Key: PAnsiChar): Integer; cdecl;
    ar_prepare: function(Report: NativeInt; Flags: Integer): Integer; cdecl;
    ar_show_dialog: function(Report: NativeInt; Owner: Pointer; Mode, Flags: Integer): Integer; cdecl;
    ar_export_prepared: function(Report: NativeInt; Path: PAnsiChar; Format: Integer): Integer; cdecl;
    ar_print: function(Report: NativeInt; Printer: PAnsiChar; Copies: Integer): Integer; cdecl;
    ar_destroy: function(Report: NativeInt): Integer; cdecl;
  end;

  /// <summary>单个独占报表会话。用 try/finally 释放实例。</summary>
  TArtsReport = class
  private
    FHandle: NativeInt;
  public
    /// <summary>从已加载的运行时创建报表。</summary>
    constructor Create;
    /// <summary>释放报表，不卸载进程内运行时。</summary>
    destructor Destroy; override;
    /// <summary>加载本地模板，清空上一份数据。</summary>
    procedure Load(const Path: string);
    /// <summary>将 UTF-8 JSON 对象数组注册为指定的表。</summary>
    procedure RegisterData(const Name: string; const Rows: UTF8String);
    /// <summary>设置当前报表的文本参数。</summary>
    procedure SetParameter(const Name, Value: string);
    /// <summary>设置允许复用脚本宿主的可信范围，空字符串清除设置。</summary>
    procedure SetHostKey(const Key: string);
    /// <summary>准备可重复导出的页面，默认不授权模板脚本。</summary>
    procedure Prepare(Flags: Integer = 0);
    /// <summary>导出到新文件，Format 取 AR_PDF 或 AR_HTML。</summary>
    procedure ExportPrepared(const Path: string; Format: Integer);
    /// <summary>在 UI 线程打开模态窗口，Owner 可传入自己的 HWND。</summary>
    procedure ShowDialog(Owner: HWND; Mode: Integer; Flags: Integer = 0);
    /// <summary>显式提交一次打印任务。空队列名沿用模板及系统设置。</summary>
    procedure Print(const Printer: string = ''; Copies: Integer = 1);
    /// <summary>仅执行显式提供的可信 C#，结果过大时抛出异常，不重试。</summary>
    class function ExecuteScript(const Source: string): string; static;
  end;

var
  /// <summary>供需要直接调用底层 14 个导出的程序使用。</summary>
  ArtsApi: TArtsReportApi;

/// <summary>在主线程启动时调用一次，从指定目录、环境变量或当前目录加载。</summary>
procedure LoadArtsReport(const Directory: string = '');
/// <summary>为本线程临时屏蔽 IEEE 754 浮点异常，结束后恢复原状态。</summary>
procedure RunArtsReport(Action: TArtsReportAction);
/// <summary>保留原始 UTF-8 字节，去除可选的文件头。</summary>
function ReadUtf8File(const Path: string): UTF8String;

implementation

uses Math;

var
  Module: HMODULE;

procedure RunArtsReport(Action: TArtsReportAction);
var
  PreviousMask: TFPUExceptionMask;
begin
  PreviousMask := SetExceptionMask([exInvalidOp, exDenormalized, exZeroDivide, exOverflow, exUnderflow, exPrecision]);
  try
    LoadArtsReport;
    Action();
  finally
    SetExceptionMask(PreviousMask);
  end;
end;

procedure LoadArtsReport(const Directory: string);
var
  Path: string;
  Api: TArtsReportApi;
  Lib: HMODULE;

  // 后续 .NET P/Invoke 按模块名查找。先按绝对路径加载，避免修改宿主 PATH。
  function LoadComponent(const FileName: string): HMODULE;
  begin
    Result := LoadLibraryExW(PWideChar(Path + FileName), 0, $00001100);
    if Result = 0 then RaiseLastOSError;
  end;

  procedure Bind(var Target; const Name: AnsiString);
  var
    Address: Pointer;
  begin
    Address := GetProcAddress(Lib, PAnsiChar(Name));
    if Address = nil then
      raise Exception.Create('ArtsReport.Runtime.dll 缺少导出 ' + string(Name));
    PPointer(@Target)^ := Address;
  end;

begin
  if Module <> 0 then Exit;
  Path := Directory;
  if Path = '' then Path := SysUtils.GetEnvironmentVariable('ARTSREPORT_RUNTIME_DIR');
  if Path = '' then Path := GetCurrentDir;
  Path := IncludeTrailingPathDelimiter(ExpandFileName(Path));
  Lib := LoadComponent('ArtsReport.Runtime.dll');
  LoadComponent('libSkiaSharp.dll');
  LoadComponent('libHarfBuzzSharp.dll');
  Bind(Api.ar_capabilities, 'ar_capabilities');
  Bind(Api.ar_last_error, 'ar_last_error');
  Bind(Api.ar_execute_script, 'ar_execute_script');
  Bind(Api.ar_dialog, 'ar_dialog');
  Bind(Api.ar_create, 'ar_create');
  Bind(Api.ar_load, 'ar_load');
  Bind(Api.ar_register_data, 'ar_register_data');
  Bind(Api.ar_set_parameter, 'ar_set_parameter');
  Bind(Api.ar_set_host_key, 'ar_set_host_key');
  Bind(Api.ar_prepare, 'ar_prepare');
  Bind(Api.ar_show_dialog, 'ar_show_dialog');
  Bind(Api.ar_export_prepared, 'ar_export_prepared');
  Bind(Api.ar_print, 'ar_print');
  Bind(Api.ar_destroy, 'ar_destroy');
  ArtsApi := Api;
  Module := Lib;
end;

function Encode(const Value: string): UTF8String;
begin
  if Pos(#0, Value) <> 0 then raise Exception.Create('参数不能含有零字符。');
  Result := UTF8Encode(Value);
end;

function ReadUtf8File(const Path: string): UTF8String;
var
  Input: TFileStream;
begin
  Input := TFileStream.Create(Path, fmOpenRead or fmShareDenyWrite);
  try
    if Input.Size >= 64 * 1024 * 1024 then raise Exception.Create('数据文件过大。');
    SetLength(Result, Input.Size);
    if Length(Result) > 0 then Input.ReadBuffer(Result[1], Length(Result));
    if (Length(Result) >= 3) and (Byte(Result[1]) = $EF) and
       (Byte(Result[2]) = $BB) and (Byte(Result[3]) = $BF) then Delete(Result, 1, 3);
  finally
    Input.Free;
  end;
end;

function DecodeBuffer(const Buffer: UTF8String): string;
begin
  Result := UTF8Decode(Copy(Buffer, 1, StrLen(PAnsiChar(Buffer))));
end;

procedure Check(Status: Integer);
var
  Buffer: UTF8String;
  Detail: string;
begin
  if Status = 0 then Exit;
  SetLength(Buffer, 65536);
  if ArtsApi.ar_last_error(PAnsiChar(Buffer), Length(Buffer)) = 0 then
    Detail := DecodeBuffer(Buffer)
  else Detail := '未能读取错误详情';
  raise Exception.CreateFmt('ArtsReport [%d] %s', [Status, Detail]);
end;

constructor TArtsReport.Create;
begin
  inherited Create;
  if Module = 0 then raise Exception.Create('请先调用 LoadArtsReport。');
  Check(ArtsApi.ar_create(FHandle));
end;

destructor TArtsReport.Destroy;
begin
  if FHandle <> 0 then ArtsApi.ar_destroy(FHandle);
  inherited Destroy;
end;

procedure TArtsReport.Load(const Path: string);
begin
  Check(ArtsApi.ar_load(FHandle, PAnsiChar(Encode(ExpandFileName(Path)))));
end;

procedure TArtsReport.RegisterData(const Name: string; const Rows: UTF8String);
begin
  if (Length(Rows) = 0) or (Pos(AnsiChar(#0), Rows) <> 0) then
    raise Exception.Create('数据不能为空或含有零字节。');
  Check(ArtsApi.ar_register_data(FHandle, PAnsiChar(Encode(Name)), PAnsiChar(Rows)));
end;

procedure TArtsReport.SetParameter(const Name, Value: string);
begin
  Check(ArtsApi.ar_set_parameter(FHandle, PAnsiChar(Encode(Name)), PAnsiChar(Encode(Value))));
end;

procedure TArtsReport.SetHostKey(const Key: string);
begin
  if Key = '' then Check(ArtsApi.ar_set_host_key(FHandle, nil))
  else Check(ArtsApi.ar_set_host_key(FHandle, PAnsiChar(Encode(Key))));
end;

procedure TArtsReport.Prepare(Flags: Integer);
begin
  Check(ArtsApi.ar_prepare(FHandle, Flags));
end;

procedure TArtsReport.ExportPrepared(const Path: string; Format: Integer);
begin
  Check(ArtsApi.ar_export_prepared(FHandle, PAnsiChar(Encode(ExpandFileName(Path))), Format));
end;

procedure TArtsReport.ShowDialog(Owner: HWND; Mode, Flags: Integer);
begin
  Check(ArtsApi.ar_show_dialog(FHandle, Pointer(Owner), Mode, Flags));
end;

procedure TArtsReport.Print(const Printer: string; Copies: Integer);
begin
  if Printer = '' then Check(ArtsApi.ar_print(FHandle, nil, Copies))
  else Check(ArtsApi.ar_print(FHandle, PAnsiChar(Encode(Printer)), Copies));
end;

class function TArtsReport.ExecuteScript(const Source: string): string;
var
  Buffer: UTF8String;
begin
  if Module = 0 then raise Exception.Create('请先调用 LoadArtsReport。');
  SetLength(Buffer, 65536);
  Check(ArtsApi.ar_execute_script(PAnsiChar(Encode(Source)), PAnsiChar(Buffer), Length(Buffer)));
  Result := DecodeBuffer(Buffer);
end;

end.
