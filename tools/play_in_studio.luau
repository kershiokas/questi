local RunService = game:GetService("RunService")
local provider = game:GetService("AnimationClipProvider")

local rig = workspace:WaitForChild("Rig")
local root = rig:WaitForChild("HumanoidRootPart")
local animator = rig:WaitForChild("Humanoid"):WaitForChild("Animator")
local home = root.CFrame
root.Anchored = true

local function travelOf(clip)
	local name = string.match(clip.Name, "^(.*) in place$")
	local module = name and rig:FindFirstChild(name .. " travel")
	return module and require(module)
end

local function play(clip)
	local animation = Instance.new("Animation")
	animation.AnimationId = provider:RegisterAnimationClip(clip)
	local track = animator:LoadAnimation(animation)
	track.Looped = false

	local travel = travelOf(clip)
	local playing = true
	track.Stopped:Once(function()
		playing = false
	end)

	print("Playing", clip.Name, if travel then "with its travel file" else "")
	track:Play(0)
	local furthest = 0
	while playing do
		furthest = math.max(furthest, track.TimePosition)
		if travel then
			root.CFrame = home * CFrame.new(travel.at(furthest))
		end
		RunService.PreSimulation:Wait()
	end
	if travel then
		root.CFrame = home * CFrame.new(travel.distance)
	end
	task.wait(1)
	root.CFrame = home
	task.wait(0.5)
end

while true do
	for _, clip in rig:GetChildren() do
		if clip:IsA("KeyframeSequence") then
			play(clip)
		end
	end
	task.wait()
end
