#define AppName "Matroska Batch Flow Test " + TestId
#define AppIdValue "MBF.Test." + TestId
#include "..\..\installer\MatroskaBatchFlow.iss"

[Setup]
SourceDir=..\..\installer

[Code]
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpReady then
    Log('Ready page: ' + WizardForm.NextButton.Caption + ' | ' + WizardForm.PageDescriptionLabel.Caption);
end;
