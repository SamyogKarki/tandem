# one full round: clean registration, connect, and what the phone saw
X="$LOCALAPPDATA/Microsoft/WindowsApps/tandem-callcheck.exe"; ADB="/c/Users/samyo/OneDrive/Desktop/Project with Claude/tandem/vendor/scrcpy-win64-v4.1/adb.exe"
T=$("$ADB" devices -l | grep -i "SM_A042" | grep -o 'transport_id:[0-9]*' | head -1 | cut -d: -f2)
"$X" off A04e | tail -1
powershell.exe -NoProfile -Command "\$b=(Get-ChildItem 'C:\Users\samyo\OneDrive\Desktop\Project with Claude\tandem\spikes\calls\bin' -Recurse -Filter CallCheck.exe | Select -First 1).DirectoryName; Get-AppxPackage SamyogKarki.TandemCallCheck | Remove-AppxPackage; Add-AppxPackage -Register \"\$b\AppxManifest.xml\"; 'package ' + (Get-AppxPackage SamyogKarki.TandemCallCheck).Version"
"$ADB" -t $T logcat -c; timeout 30 "$X" hold A04e ${1:-14} | tail -n +2
echo "--- phone"; "$ADB" -t $T exec-out logcat -d -v time | grep -aE "connectHfpNative|HeadsetServiceJni.*ConnectionStateCallback|failed to setup SLC|HeadsetStateMachine.*(Connected|Audio)" | sed -E 's/([0-9A-Fa-f]{2}:){4}/xx:xx:xx:xx:/g' | cut -c1-140
