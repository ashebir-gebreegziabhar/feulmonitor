import requests, json, uuid, io
B="http://127.0.0.1:5099"
tok=str(uuid.uuid4())
def post(ep, fields, files=None):
    r=requests.post(B+ep, data=fields, files=files); return r.json()
# EXACT field set the Razor form posts (hidden ids, station, reason, justification, quantity, token, antiforgery)
valid={"OverrideRequestId":"","VehicleId":"5","RequestReferenceNumber":"","SubmissionToken":tok,"StationId":"2",
       "Reason":"Medical emergency","DetailedJustification":"Ambulance transfer for a critical patient; the vehicle must refuel before the 72h window ends.",
       "RequestedQuantity":"40.00","__RequestVerificationToken":"x"}
doc=lambda: {"SupportingDocuments":("letter.pdf",io.BytesIO(b"%PDF-1.4 test"),"application/pdf")}
fails=0
def check(name,cond,detail=""):
    global fails; ok=bool(cond); fails+=0 if ok else 1; print(("PASS " if ok else "FAIL ")+name+("" if ok else "  -> "+str(detail)))

print("=== real ASP.NET Core MVC model binding + validation of the override form ===")
r=post("/after",valid,doc()); m=r["model"]
check("valid submission now passes validation", r["valid"], r["errors"])
check("fields bound: station, vehicle, reason, qty, token", m["stationId"]==2 and m["vehicleId"]==5 and m["reason"]=="Medical emergency" and m["requestedQuantity"]==40 and m["submissionToken"]==tok, m)
check("supporting document is bound with its bytes", m["files"]==["letter.pdf:13"], m["files"])
check("valid submission WITHOUT documents also passes", post("/after",valid)["valid"])

print("\n--- required-field validation (messages shown to the user) ---")
def invalid(**over):
    f=dict(valid); f.update(over); r=post("/after",f); return r
r=invalid(DetailedJustification=""); check("missing justification -> clear message", not r["valid"] and r["errors"].get("DetailedJustification")==["Enter the detailed justification for this override."], r["errors"])
r=invalid(DetailedJustification="too short"); check("justification < 10 chars -> clear message", r["errors"].get("DetailedJustification")==["The justification must be between 10 and 5,000 characters."], r["errors"])
r=invalid(DetailedJustification="x"*5001); check("justification > 5000 chars rejected", "DetailedJustification" in r["errors"])
r=invalid(Reason=""); check("missing reason -> clear message", r["errors"].get("Reason")==["Please state the reason for this override."], r["errors"])
r=invalid(Reason="x"*501); check("reason > 500 chars rejected (DB column is varchar(500))", "Reason" in r["errors"])
r=invalid(StationId="0"); check("station not selected -> clear message", r["errors"].get("StationId")==["Select the relevant station."], r["errors"])
r=invalid(StationId=""); check("empty station rejected", not r["valid"] and "StationId" in r["errors"], r["errors"])
r=invalid(VehicleId="0"); check("missing vehicle -> clear message", "VehicleId" in r["errors"], r["errors"])
r=invalid(RequestedQuantity="0"); check("quantity 0 -> clear message", r["errors"].get("RequestedQuantity")==["Requested quantity must be greater than zero."], r["errors"])
r=invalid(RequestedQuantity="-5"); check("negative quantity rejected", "RequestedQuantity" in r["errors"])
r=invalid(RequestedQuantity="abc"); check("non-numeric quantity rejected", not r["valid"], r["errors"])

print("\n--- over-posting is blocked (server-only properties cannot be set by a client) ---")
f=dict(valid); f.update({"VehicleCategoryName":"HACKED","PlateNumber":"HACKED","FuelTypeName":"HACKED","Stations[0].Id":"99","ExistingAttachments[0].StoredFileName":"../../etc/passwd"})
r=post("/after",f); m=r["model"]
check("server-only props ignored; Stations/ExistingAttachments not bindable", r["valid"] and m["vehicleCategoryName"]=="" and m["plateNumber"]=="" and m["stations"]==0 and m["existing"]==0, m)
print(f"\n{'ALL PASSED' if not fails else str(fails)+' FAILED'}")

print("\n--- browser sends an EMPTY file part when no document is chosen ---")
files=[("SupportingDocuments",("",b"",  "application/octet-stream"))]
r=requests.post(B+"/after",data=valid,files=files).json()
check("empty file part (no document chosen) is ignored by MVC: valid, zero files bound", r["valid"] and r["model"]["files"]==[], r)
