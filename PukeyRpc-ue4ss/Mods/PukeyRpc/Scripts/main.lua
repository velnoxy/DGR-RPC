-- PukeyRpc (UE4SS Lua mod). READ-ONLY: never writes to game objects.
-- Every 2s it snapshots game state into state.json; bridge.ps1 forwards it to Discord.

local function try(f) local ok, v = pcall(f); if ok then return v end return nil end

-- Resolve this mod's folder from the script path (Mods/PukeyRpc/Scripts/main.lua).
local src = (debug.getinfo(1, "S").source or ""):gsub("^@", "")
local MOD_DIR = src:match("^(.*)[/\\]Scripts[/\\][^/\\]+$") or "."
MOD_DIR = MOD_DIR:gsub("/", "\\")
local STATE = MOD_DIR .. "\\state.json"
local TMP = MOD_DIR .. "\\state.tmp"
local LAUNCHER = MOD_DIR .. "\\launcher.txt"

local function num(f)
  local v = try(f)
  v = tonumber(v)
  if v == nil then return "null" end
  return string.format("%d", math.floor(v))
end

local function valid(o)
  if o == nil then return false end
  local ok, r = pcall(function() return o:IsValid() end)
  return ok and r == true
end

-- "menu" | "search" | "match". Pawn class tells match from search (same map for both).
local function detectScreen(mgValid)
  -- Verified: main menu runs in /Game/Bacchus/Maps/Boot (pawn is a generic Engine Pawn).
  local world = try(function() return FindFirstOf("World"):GetFullName() end)
  if world and world:find("/Maps/Boot", 1, true) then return "menu" end
  local pc = try(function() return FindFirstOf("PlayerController") end)
  local pawn = pc and try(function() return pc.Pawn:GetClass():GetFullName() end) or nil
  if pawn then
    if pawn:find("Drinker_Player", 1, true) then return "match" end
    if pawn:find("Player_Search", 1, true) or pawn:find("Search", 1, true) then return "search" end
  end
  return "menu" -- unknown screens (loading, transitions) fall back to the menu text
end

-- Pause menu: the game exposes BCS_UserSettingsSubsystem:IsGameMenuOpen() (bool getter, no parameters).
-- UFunctions must be called on the game thread, so it is sampled there and cached for the async snapshot.
local cachedPaused = false
local function samplePaused()
  ExecuteInGameThread(function()
    local us = try(function() return FindFirstOf("BCS_UserSettingsSubsystem") end)
    if valid(us) then
      cachedPaused = (try(function() return us:IsGameMenuOpen() end) == true)
    else
      cachedPaused = false
    end
  end)
end

local function snapshot()
  local prog = try(function() return FindFirstOf("BCS_PlayerProgressSubsystem") end)
  local mg = try(function() return FindFirstOf("BCS_MainGameSubsystem") end)
  if not valid(prog) then prog = nil end
  if not valid(mg) then mg = nil end

  local screen = detectScreen(mg ~= nil)
  local f = {}
  f[#f + 1] = '"ts":' .. os.time()
  f[#f + 1] = '"screen":"' .. screen .. '"'
  f[#f + 1] = '"paused":' .. ((screen ~= "menu" and cachedPaused) and "true" or "false")
  if prog then
    f[#f + 1] = '"level":' .. num(function() return prog.CurrentGameLevel end)
    f[#f + 1] = '"round":' .. num(function() return prog.CurrentRound end)
    f[#f + 1] = '"wins":' .. num(function() return prog.CurrentLevelWinCount end)
    f[#f + 1] = '"handLimit":' .. num(function() return prog.BaseHandLimit end)
  end
  if mg and screen == "match" then
    f[#f + 1] = '"turn":' .. num(function() return mg.CurrentTurn end)
    f[#f + 1] = '"cards":' .. num(function() return mg.PlayerDrinkHand:GetArrayNum() end)
    f[#f + 1] = '"myIntox":' .. num(function() return mg.Player.DrinkerStatus.AlcoholCurrent end)
    f[#f + 1] = '"myMax":' .. num(function() return mg.Player.DrinkerStatus.AlcoholMax end)
    f[#f + 1] = '"femIntox":' .. num(function() return mg.Bartender.DrinkerStatus.AlcoholCurrent end)
    f[#f + 1] = '"femMax":' .. num(function() return mg.Bartender.DrinkerStatus.AlcoholMax end)
    f[#f + 1] = '"cups":' .. num(function() return mg.Board.Glasses:GetArrayNum() end)
  end
  return "{" .. table.concat(f, ",") .. "}"
end

local function write(json)
  -- write to temp then rename so the bridge never reads a half-written file
  local fh = io.open(TMP, "w")
  if not fh then return end
  fh:write(json); fh:close()
  os.remove(STATE)
  os.rename(TMP, STATE)
end

-- Start the PukeyRpc app (tray, no window) once; it is single-instance and quits with the game
-- unless the user keeps it running via "start with Windows". The installer writes launcher.txt.
local function launchApp()
  local fh = io.open(LAUNCHER, "r")
  if not fh then return end
  local exe = (fh:read("*l") or ""):gsub("[\r\n]", "")
  fh:close()
  if exe == "" then return end
  -- Never run a missing file: that would leave an error dialog behind a console window.
  local probe = io.open(exe, "rb")
  if not probe then return end
  probe:close()
  -- os.execute shows a console for a split second (the game is a GUI process); it closes by itself.
  try(function() os.execute('start "" "' .. exe .. '" --mod') end)
end

launchApp()
LoopAsync(2000, function()
  try(samplePaused)
  local json = try(snapshot)
  if json then try(function() write(json) end) end
  return false -- keep looping
end)
print("[PukeyRpc] loaded, dir=" .. MOD_DIR .. "\n")
