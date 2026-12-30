program SalesDelphi;

{$IFDEF FPC}
  {$MODE DELPHIUNICODE}
  {$CODEPAGE UTF8}
{$ELSE}
  {$APPTYPE CONSOLE}
{$ENDIF}

uses SysUtils, ArtsReport;

procedure Run;
var
  Action: string;
  Report: TArtsReport;
begin
  Action := LowerCase(ParamStr(1));
  if ParamCount = 0 then Action := 'pdf';
  if (ParamCount > 1) or ((Action <> 'pdf') and (Action <> 'html') and
     (Action <> 'preview') and (Action <> 'design') and
     (Action <> 'script') and (Action <> 'print')) then
    raise Exception.Create('SalesDelphi [pdf|html|preview|design|script|print]');
  if Action = 'script' then
  begin
    WriteLn(TArtsReport.ExecuteScript('return 6*7;'));
    Exit;
  end;

  Report := TArtsReport.Create;
  try
    Report.Load('hello.artsreport.json');
    Report.RegisterData('Items', ReadUtf8File('items.json'));
    Report.SetParameter('Caption', '销售清单 · Delphi');
    if Action = 'preview' then Report.ShowDialog(0, AR_PREVIEW)
    else if Action = 'design' then Report.ShowDialog(0, AR_DESIGN, AR_DESIGN_SAMPLE)
    else if Action = 'print' then Report.Print
    else
    begin
      Report.Prepare;
      if Action = 'html' then Report.ExportPrepared('sales-delphi.html', AR_HTML)
      else Report.ExportPrepared('sales-delphi.pdf', AR_PDF);
      WriteLn('sales-delphi.' + Action);
    end;
  finally
    Report.Free;
  end;
end;

begin
  try
    RunArtsReport(Run);
  except
    on E: Exception do
    begin
      WriteLn(ErrOutput, E.Message);
      ExitCode := 1;
    end;
  end;
end.
