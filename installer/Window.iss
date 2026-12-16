; The setup's window: the app's colours drifting behind a glass card, with the
; words and the progress of each step on it. The pictures in art\ are drawn by
; the app itself (ControlDeck.App.exe --setup-art installer\art).
;
; Inno Setup's own pages stay underneath and do the work: a button here presses
; the one there. With a contrast theme, a screen reader or /PLAINWINDOW they are
; shown as they are.

[Files]
Source: "art\*.png"; Flags: dontcopy

[Code]
const
  WindowWide = 720;
  WindowHigh = 440;
  CardLeft = 340;
  CardWide = 332;
  DotnetPage = 'https://dotnet.microsoft.com/download/dotnet/10.0';

type
  TSpot = record
    Left, Top, Wide, High: Integer;
    Caption: String;
  end;

var
  Own, Moves, WasDown, Installing, Finished, Missing, Changed: Boolean;
  ArtScale, Hot, Steps: Integer;
  Theme, Icons: String;
  GroundColour, TextColour, QuietColour, BrandColour, OnBrandColour: TColor;
  Title, Said, Doing: String;
  RowIcons, RowTexts: array[0..3] of String;
  Shown: Extended;
  Clock: Longword;

  // What can be pressed: the main button, the plain one, the cross and the folder's Change.
  Spots: array[0..3] of TSpot;

  // Everything is drawn on Sheet, then shown at once: pictures laid over each other would cover what is behind them.
  Scene: TBitmapImage;
  Sheet, Front, Main, MainOver, Plain, PlainOver, CloseOver, Track, Fill, Knob, Tick: TBitmap;
  Blobs: array[0..2] of TBitmap;

function SetTimer(Wnd, Id, Elapse, Proc: Longword): Longword; external 'SetTimer@user32.dll stdcall setuponly';
function KillTimer(Wnd, Id: Longword): Longint; external 'KillTimer@user32.dll stdcall setuponly';
function GetCursorPos(var Point: TPoint): Longint; external 'GetCursorPos@user32.dll stdcall setuponly';
function GetAsyncKeyState(Key: Longint): Smallint; external 'GetAsyncKeyState@user32.dll stdcall setuponly';
function GetForegroundWindow: Longint; external 'GetForegroundWindow@user32.dll stdcall setuponly';
function ReleaseCapture: Longint; external 'ReleaseCapture@user32.dll stdcall setuponly';
function SendMessageW(Wnd, Msg, WParam, LParam: Longint): Longint; external 'SendMessageW@user32.dll stdcall setuponly';
function GetWindowLongW(Wnd, Index: Longint): Longint; external 'GetWindowLongW@user32.dll stdcall setuponly';
function SetWindowLongW(Wnd, Index, Value: Longint): Longint; external 'SetWindowLongW@user32.dll stdcall setuponly';
function GetSystemMetrics(Index: Longint): Longint; external 'GetSystemMetrics@user32.dll stdcall setuponly';
function GetDpiForSystem: Longint; external 'GetDpiForSystem@user32.dll stdcall delayload setuponly';
function AskWindows(Action, Param: Longint; var Value: Longint; Change: Longint): Longint; external 'SystemParametersInfoW@user32.dll stdcall setuponly';
function DwmSetWindowAttribute(Wnd, Attribute: Longint; var Value: Longint; Size: Longint): Longint; external 'DwmSetWindowAttribute@dwmapi.dll stdcall delayload setuponly';

function AlphaBlend(Target, Left, Top, Wide, High, Source, SourceLeft, SourceTop, SourceWide, SourceHigh, Blend: Longint): Longint; external 'AlphaBlend@msimg32.dll stdcall setuponly';

function HasDesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
begin
#ifdef NoRuntime
  Result := False;
  Exit;
#endif
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

function S(Value: Integer): Integer;
begin
  Result := (Value * ArtScale + 50) div 100;
end;

function IsOn(Question: Integer): Boolean;
var
  Value: Longint;
begin
  Value := 0;
  Result := (AskWindows(Question, 0, Value, 0) <> 0) and (Value <> 0);
end;

function Picture(Name: String): TBitmap;
var
  FileName: String;
  Png: TPngImage;
begin
  FileName := Format('%s-%d.png', [Name, ArtScale]);
  ExtractTemporaryFile(FileName);
  Png := TPngImage.Create;
  try
    Png.LoadFromFile(ExpandConstant('{tmp}\') + FileName);
    Result := TBitmap.Create;
    Result.Assign(Png);
  finally
    Png.Free;
  end;
end;

// The left part of a picture, with what is see-through in it.
procedure Lay(Left, Top, Wide: Integer; Art: TBitmap);
begin
  AlphaBlend(Sheet.Canvas.Handle, Left, Top, Wide, Art.Height, Art.Canvas.Handle, 0, 0, Wide, Art.Height, $01FF0000);
end;

procedure SetText(FontName: String; Size: Integer; Colour: TColor);
begin
  Sheet.Canvas.Font.Name := FontName;
  Sheet.Canvas.Font.Height := -S(Size);
  Sheet.Canvas.Font.Color := Colour;
  Sheet.Canvas.Brush.Style := bsClear;
end;

// Text in lines that fit, broken at spaces and after the backslashes of a folder.
procedure DrawText(Left, Top, Wide, LineHigh: Integer; Text: String);
var
  Line, Word: String;
  I: Integer;
begin
  Line := '';
  Word := '';
  Top := S(Top);
  for I := 1 to Length(Text) do begin
    Word := Word + Text[I];
    if (Text[I] = ' ') or (Text[I] = '\') or (I = Length(Text)) then begin
      if (Line <> '') and (Sheet.Canvas.TextWidth(Line + Trim(Word)) > S(Wide)) then begin
        Sheet.Canvas.TextOut(S(Left), Top, Line);
        Top := Top + S(LineHigh);
        Line := '';
      end;
      Line := Line + Word;
      Word := '';
    end;
  end;
  Sheet.Canvas.TextOut(S(Left), Top, Line);
end;

procedure DrawCaption(Index: Integer);
begin
  Sheet.Canvas.TextOut(
    Spots[Index].Left + (Spots[Index].Wide - Sheet.Canvas.TextWidth(Spots[Index].Caption)) div 2,
    Spots[Index].Top + (Spots[Index].High - Sheet.Canvas.TextHeight(Spots[Index].Caption)) div 2,
    Spots[Index].Caption);
end;

procedure DrawButton(Index: Integer; Usual, Over: TBitmap; Colour: TColor);
begin
  if Spots[Index].Caption = '' then
    Exit;
  if Hot = Index then
    Lay(Spots[Index].Left, Spots[Index].Top, Over.Width, Over)
  else
    Lay(Spots[Index].Left, Spots[Index].Top, Usual.Width, Usual);
  SetText('Segoe UI Semibold', 13, Colour);
  DrawCaption(Index);
end;

procedure DrawBlobs;
var
  I, X, Y: Integer;
  Way: Extended;
begin
  for I := 0 to 2 do begin
    // There and back again, slow at both ends.
    Way := (1 - Cos(Pi * Steps / (200 + I * 60))) / 2;
    case I of
      0: begin X := S(-110) + Round(S(170) * Way); Y := S(-130) + Round(S(110) * Way); end;
      1: begin X := S(430) - Round(S(190) * Way); Y := S(160) - Round(S(150) * Way); end;
      2: begin X := S(130) + Round(S(190) * Way); Y := S(250) - Round(S(70) * Way); end;
    end;
    Lay(X, Y, Blobs[I].Width, Blobs[I]);
  end;
end;

procedure DrawProgress;
var
  Wide: Integer;
begin
  SetText('Segoe UI Semibold', 46, TextColour);
  DrawText(CardLeft - 2, 176, CardWide, 60, IntToStr(Round(Shown * 100)) + '%');
  Lay(S(CardLeft), S(262), Track.Width, Track);
  Wide := Round(Fill.Width * Shown);
  if Wide > S(6) then begin
    Lay(S(CardLeft), S(262), Wide, Fill);
    Lay(S(CardLeft) + Wide - Knob.Width div 2 - S(4), S(267) - Knob.Height div 2, Knob.Width, Knob);
  end;
  SetText('Segoe UI', 12, QuietColour);
  DrawText(CardLeft, 288, CardWide, 17, Doing);
end;

procedure Draw;
var
  I, Top: Integer;
begin
  Changed := False;
  Sheet.Canvas.Brush.Style := bsSolid;
  Sheet.Canvas.Brush.Color := GroundColour;
  Sheet.Canvas.Pen.Color := GroundColour;
  Sheet.Canvas.Rectangle(0, 0, Sheet.Width, Sheet.Height);
  DrawBlobs;
  Lay(0, 0, Front.Width, Front);

  Top := 72;
  if Finished then begin
    Lay(S(CardLeft), S(84), Tick.Width, Tick);
    Top := 166;
  end;
  SetText('Segoe UI Semibold', 21, TextColour);
  DrawText(CardLeft, Top, CardWide, 28, Title);
  SetText('Segoe UI', 13, QuietColour);
  DrawText(CardLeft, Top + 34, CardWide, 19, Said);

  for I := 0 to 3 do
    if RowTexts[I] <> '' then begin
      SetText(Icons, 16, BrandColour);
      DrawText(CardLeft, 161 + I * 46, 24, 20, RowIcons[I]);
      SetText('Segoe UI', 13, TextColour);
      if (I = 0) and (Spots[3].Caption <> '') then
        DrawText(CardLeft + 32, 160, 236, 18, RowTexts[I])
      else
        DrawText(CardLeft + 32, 160 + I * 46, CardWide - 32, 18, RowTexts[I]);
    end;
  if Installing then
    DrawProgress;

  DrawButton(0, Main, MainOver, OnBrandColour);
  DrawButton(1, Plain, PlainOver, TextColour);
  if Spots[2].Caption <> '' then begin
    if Hot = 2 then
      Lay(Spots[2].Left, Spots[2].Top, CloseOver.Width, CloseOver);
    SetText(Icons, 11, TextColour);
    DrawCaption(2);
  end;
  if Spots[3].Caption <> '' then begin
    SetText('Segoe UI Semibold', 13, BrandColour);
    if Hot = 3 then
      Sheet.Canvas.Font.Style := [fsUnderline];
    DrawCaption(3);
    Sheet.Canvas.Font.Style := [];
  end;
  Scene.Bitmap := Sheet;
end;

procedure SetRow(Index: Integer; Icon, Text: String);
begin
  RowIcons[Index] := Icon;
  RowTexts[Index] := Text;
end;

procedure SetStep(NewTitle, NewSaid, MainCaption, PlainCaption: String);
var
  I: Integer;
begin
  Title := NewTitle;
  Said := NewSaid;
  Spots[0].Caption := MainCaption;
  Spots[1].Caption := PlainCaption;
  Spots[2].Caption := '';
  Spots[3].Caption := '';
  for I := 0 to 3 do
    SetRow(I, '', '');
  Hot := -1;
  Changed := True;

  // Enter and Esc press these.
  WizardForm.NextButton.Caption := MainCaption;
  WizardForm.CancelButton.Caption := PlainCaption;
end;

procedure ShowReady;
begin
  Missing := not HasDesktopRuntime();
  if Missing then begin
    SetStep('One thing first', 'The app needs the .NET 10 Desktop Runtime from Microsoft, which this laptop does not have yet.', 'Get it', 'Check again');
    SetRow(1, '', 'Get it opens Microsoft''s page. Take the Desktop Runtime for x64 and install it.');
    SetRow(2, '', 'Then come back here and press Check again.');
    Exit;
  end;

  if WizardForm.PrevAppDir <> '' then
    SetStep('Update to {#AppVersion}', 'Your settings, profiles and recordings stay as they are.', 'Update', 'Cancel')
  else
    SetStep('Ready to install', 'Version {#AppVersion}', 'Install', 'Cancel');
  SetRow(0, '', WizardForm.DirEdit.Text);
  SetRow(1, '', 'Starts with Windows and stays beside the clock');
  SetRow(2, '', 'A small service reads the sensors and sets the fan');
  SetRow(3, '', 'An independent app, not made by MSI');
  Spots[3].Caption := 'Change';
end;

procedure PressNext;
begin
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure MainClick(Sender: TObject);
var
  Code: Integer;
begin
  if Missing then
    ShellExecAsOriginalUser('open', DotnetPage, '', '', SW_SHOWNORMAL, ewNoWait, Code)
  else
    PressNext;
end;

procedure PlainClick(Sender: TObject);
begin
  if Missing then
    ShowReady
  else if WizardForm.CurPageID = wpFinished then begin
    if WizardForm.RunList.Items.Count > 0 then
      WizardForm.RunList.Checked[0] := False;
    PressNext;
  end else
    WizardForm.Close;
end;

procedure CloseClick(Sender: TObject);
begin
  if WizardForm.CurPageID = wpFinished then
    PlainClick(Sender)
  else
    WizardForm.Close;
end;

procedure ChangeClick(Sender: TObject);
var
  Folder: String;
begin
  Folder := WizardForm.DirEdit.Text;
  if BrowseForFolder('Choose the folder the app goes into.', Folder, True) then begin
    if CompareText(ExtractFileName(Folder), '{#AppFolder}') <> 0 then
      Folder := AddBackslash(Folder) + '{#AppFolder}';
    WizardForm.DirEdit.Text := Folder;
    ShowReady;
  end;
end;

procedure SceneClick(Sender: TObject);
begin
  case Hot of
    0: MainClick(Sender);
    1: PlainClick(Sender);
    2: CloseClick(Sender);
    3: ChangeClick(Sender);
  end;
end;

procedure MakeSpot(Index, Left, Top, Wide, High: Integer);
begin
  Spots[Index].Left := S(Left);
  Spots[Index].Top := S(Top);
  Spots[Index].Wide := S(Wide);
  Spots[Index].High := S(High);
end;

procedure FollowMouse;
var
  Point: TPoint;
  I, Now: Integer;
  Down, Inside: Boolean;
begin
  GetCursorPos(Point);
#ifdef LookOnly
  if Steps < 63 then
    Log(Format('Mouse at %d,%d', [Point.X, Point.Y]));
#endif
  Point.X := Point.X - WizardForm.Left;
  Point.Y := Point.Y - WizardForm.Top;
  Inside := (Point.X >= 0) and (Point.Y >= 0) and (Point.X < WizardForm.Width) and (Point.Y < WizardForm.Height);
  Now := -1;
  for I := 0 to 3 do
    if (Spots[I].Caption <> '') and (Point.X >= Spots[I].Left) and (Point.X < Spots[I].Left + Spots[I].Wide)
      and (Point.Y >= Spots[I].Top) and (Point.Y < Spots[I].Top + Spots[I].High) then
      Now := I;
  if Now <> Hot then begin
    Hot := Now;
    Changed := True;
    if Now >= 0 then
      Scene.Cursor := crHand
    else
      Scene.Cursor := crDefault;
  end;

  // The window has no title bar: it is moved by anything that is not a button.
  Down := GetAsyncKeyState(1) < 0;
  if Down and not WasDown and Inside and (Now < 0) and (GetForegroundWindow = WizardForm.Handle) then begin
    WasDown := True;
    ReleaseCapture;
    SendMessageW(WizardForm.Handle, $0112, $F012, 0);
    Down := GetAsyncKeyState(1) < 0;
  end;
  WasDown := Down;
end;

procedure FollowProgress;
var
  Share: Extended;
begin
  Share := 0;
  if WizardForm.ProgressGauge.Max > 0 then
    Share := WizardForm.ProgressGauge.Position * 1.0 / WizardForm.ProgressGauge.Max;
  if Share <> Shown then begin
    Shown := Shown + (Share - Shown) * 0.3;
    if Abs(Share - Shown) < 0.004 then
      Shown := Share;
    Changed := True;
  end;
  if Doing <> WizardForm.StatusLabel.Caption then begin
    Doing := WizardForm.StatusLabel.Caption;
    Changed := True;
  end;
end;

procedure OnClock(Wnd, Msg, Id, Time: Longword);
begin
  FollowMouse;
  if Installing then
    FollowProgress;
  if Moves then
    Steps := Steps + 1;
  if Changed or (Moves and (Steps mod 2 = 0)) then
    Draw;
end;

procedure MakeWindow;
var
  Dpi, I: Integer;
  Corner: Longint;
  Version: TWindowsVersion;
begin
  Dpi := 96;
  try
    Dpi := GetDpiForSystem;
  except
  end;
  ArtScale := 100;
  if Dpi >= 120 then ArtScale := 125;
  if Dpi >= 144 then ArtScale := 150;
  if Dpi >= 192 then ArtScale := 200;
#ifdef ArtScale
  ArtScale := {#ArtScale};
#endif

  if IsDarkInstallMode then begin
    Theme := 'dark-';
    GroundColour := $130A07; TextColour := $FCF8F6; QuietColour := $CCBDB6; BrandColour := $EAC939; OnBrandColour := $180F0B;
  end else begin
    Theme := 'light-';
    GroundColour := $F3E6DF; TextColour := $1F1410; QuietColour := $635048; BrandColour := $8A6900; OnBrandColour := $FFFFFF;
  end;
  GetWindowsVersionEx(Version);
  Icons := 'Segoe Fluent Icons';
  if Version.Build < 22000 then
    Icons := 'Segoe MDL2 Assets';

  WizardForm.OuterNotebook.Visible := False;
  WizardForm.Bevel.Visible := False;
  WizardForm.BeveledLabel.Visible := False;
  WizardForm.Constraints.MinWidth := 0;
  WizardForm.Constraints.MinHeight := 0;
  WizardForm.BorderStyle := bsNone;
  WizardForm.ClientWidth := S(WindowWide);
  WizardForm.ClientHeight := S(WindowHigh);
  WizardForm.Position := poDesigned;
  WizardForm.Left := (GetSystemMetrics(0) - WizardForm.Width) div 2;
  WizardForm.Top := (GetSystemMetrics(1) - WizardForm.Height) div 2;

  // Inno Setup's buttons stay within reach of the keyboard, out of sight.
  WizardForm.NextButton.Anchors := [akLeft, akTop];
  WizardForm.CancelButton.Anchors := [akLeft, akTop];
  WizardForm.BackButton.Anchors := [akLeft, akTop];

  // Put together out of sight, or it would flicker; and with the round corners of Windows 11.
  SetWindowLongW(WizardForm.Handle, -20, GetWindowLongW(WizardForm.Handle, -20) or $02000000);
  Corner := 2;
  try
    DwmSetWindowAttribute(WizardForm.Handle, 33, Corner, 4);
  except
  end;

  Front := Picture(Theme + 'front');
  Main := Picture(Theme + 'main');
  MainOver := Picture(Theme + 'main-over');
  Plain := Picture(Theme + 'plain');
  PlainOver := Picture(Theme + 'plain-over');
  CloseOver := Picture(Theme + 'close-over');
  Track := Picture(Theme + 'track');
  Fill := Picture(Theme + 'fill');
  Knob := Picture(Theme + 'knob');
  Tick := Picture(Theme + 'done');
  for I := 0 to 2 do
    Blobs[I] := Picture(Format('blob%d', [I + 1]));
  Sheet := TBitmap.Create;
  Sheet.Width := S(WindowWide);
  Sheet.Height := S(WindowHigh);
  Scene := TBitmapImage.Create(WizardForm);
  Scene.Parent := WizardForm;
  Scene.SetBounds(0, 0, Sheet.Width, Sheet.Height);
  Scene.OnClick := @SceneClick;

  MakeSpot(0, 522, 356, 150, 38);
  MakeSpot(1, 402, 356, 110, 38);
  MakeSpot(2, 681, 9, 30, 30);
  MakeSpot(3, 620, 158, 54, 22);
  Steps := 60;
  ShowReady;
  Draw;

  Moves := IsOn($1042);
  Clock := SetTimer(0, 0, 33, CreateCallback(@OnClock));
end;

procedure InitializeWizard;
begin
  Own := not HighContrastActive and not IsOn($0046) and (Pos('/PLAINWINDOW', Uppercase(GetCmdTail)) = 0);
  if Own then
    MakeWindow;
end;

procedure DeinitializeSetup;
begin
  if Clock <> 0 then
    KillTimer(0, Clock);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
begin
  Result := True;
  if (CurPageID <> wpSelectDir) or HasDesktopRuntime() then
    Exit;
  Result := False;
  if Own then
    ShowReady
  else if MsgBox('This app needs the .NET 10 Desktop Runtime (x64) from Microsoft.' + #13#10 + 'Open its page now? Install it, then press Next again.', mbConfirmation, MB_YESNO) = IDYES then
    ShellExecAsOriginalUser('open', DotnetPage, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if not Own then
    Exit;
  WizardForm.NextButton.Left := -5000;
  WizardForm.CancelButton.Left := -5000;
  WizardForm.BackButton.Left := -5000;
  Installing := (CurPageID = wpInstalling) or (CurPageID = wpPreparing);
  Finished := CurPageID = wpFinished;
#ifdef LookOnly
  // Pictures of the window can be taken without getting in anyone's way.
  if ExpandConstant('{param:OutOfSight|no}') = 'yes' then
    WizardForm.Left := -4000;
#endif
  if CurPageID = wpSelectDir then
    ShowReady
  else if Installing then begin
    if WizardForm.PrevAppDir <> '' then
      SetStep('Updating…', 'Version {#AppVersion} is being put in place.', '', '')
    else
      SetStep('Installing…', 'This takes a few seconds.', '', '');
    Spots[2].Caption := '';
  end else if Finished then
    SetStep('All set', 'The app is installed. You find it in the Start menu and beside the clock. Right-click its icon there for the quick settings.', 'Open the app', 'Close');
  Draw;
end;
