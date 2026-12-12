// Mouse Stabilizer - tremor and dyskinesia filter for mouse input on Windows
// Copyright (C) 2026 Manuel Tomasello
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Configuration;

public sealed class SettingsStore
{
    private readonly string _filePath;

    public SettingsStore(string? filePath = null)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseStabilizer");
        Directory.CreateDirectory(directory);
        _filePath = filePath ?? Path.Combine(directory, "settings.json");
    }

    public MotionSettings Load()
    {
        if (!File.Exists(_filePath))
            return new MotionSettings();

        using var stream = File.OpenRead(_filePath);
        return JsonSerializer.Deserialize<MotionSettings>(stream, CreateOptions()) ?? new MotionSettings();
    }

    public void Save(MotionSettings settings)
    {
        var temporaryPath = _filePath + ".tmp";
        using (var stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, settings, CreateOptions());
        }
        File.Move(temporaryPath, _filePath, true);
    }

    public void Reset() => Save(new MotionSettings());

    private static JsonSerializerOptions CreateOptions() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}
