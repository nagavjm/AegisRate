-- AegisRate Atomic Sliding Window Counter Rate Limiter
--
-- KEYS[1] = current window counter key
-- KEYS[2] = previous window counter key
--
-- ARGV[1] = limit (positive integer)
-- ARGV[2] = window size in milliseconds (positive integer)
-- ARGV[3] = elapsed milliseconds within the current window (0 <= elapsed <= windowMs)
-- ARGV[4] = key TTL in milliseconds (typically 2 * windowMs + buffer)
--
-- Returns an array:
--   [1] allowed (1 = allowed, 0 = rejected)
--   [2] currentWindowCount (after evaluation; unchanged on rejection)
--   [3] previousWindowCount
--   [4] previousWindowWeight (stringified float in [0.0, 1.0])
--   [5] weightedCount (stringified float after evaluation)
--   [6] remaining (integer >= 0)
--   [7] retryAfterMs (integer; 0 when allowed)

local currentKey = KEYS[1]
local previousKey = KEYS[2]

local limit = tonumber(ARGV[1])
local windowMs = tonumber(ARGV[2])
local elapsedMs = tonumber(ARGV[3])
local ttlMs = tonumber(ARGV[4])
local epsilon = 1e-9

local previousCount = tonumber(redis.call('GET', previousKey) or '0')
local currentCount = tonumber(redis.call('GET', currentKey) or '0')

local rawWeight = (windowMs - elapsedMs) / windowMs
local weight = rawWeight
if weight < 0 then
    weight = 0
elseif weight > 1 then
    weight = 1
end

local weightedBefore = currentCount + (previousCount * weight)
local weightedIfAllowed = weightedBefore + 1

if weightedIfAllowed <= limit + epsilon then
    currentCount = redis.call('INCR', currentKey)

    -- Ensure the key always has an expiration so counters never leak indefinitely.
    if currentCount == 1 or redis.call('PTTL', currentKey) < 0 then
        redis.call('PEXPIRE', currentKey, ttlMs)
    end

    local weightedAfter = currentCount + (previousCount * weight)
    local remaining = math.floor(limit - weightedAfter + epsilon)
    if remaining < 0 then
        remaining = 0
    end

    return {
        1,
        currentCount,
        previousCount,
        string.format('%.12f', weight),
        string.format('%.12f', weightedAfter),
        remaining,
        0
    }
end

local remainingInWindowMs = math.max(1, windowMs - elapsedMs)
local retryAfterMs = remainingInWindowMs

if previousCount > 0 then
    local overflow = weightedIfAllowed - limit
    if overflow <= 0 then
        retryAfterMs = 1
    else
        local estimatedMs = math.ceil((overflow / previousCount) * windowMs)
        retryAfterMs = math.max(1, math.min(estimatedMs, remainingInWindowMs))
    end
end

return {
    0,
    currentCount,
    previousCount,
    string.format('%.12f', weight),
    string.format('%.12f', weightedBefore),
    0,
    retryAfterMs
}
