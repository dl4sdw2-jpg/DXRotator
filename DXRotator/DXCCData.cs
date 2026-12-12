// =====================================================================================
//  DXRotator
//  Copyright (c) 2026 Jürgen Häfele (DL4SDW)
//
//  This program is free software: you can redistribute it and/or modify it under the
//  terms of the GNU General Public License as published by the Free Software Foundation,
//  either version 3 of the License, or (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful, but WITHOUT ANY
//  WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
//  PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License along with this
//  program. If not, see <https://www.gnu.org/licenses/>.
// =====================================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DXRotator
{
    /// <summary>
    /// One record of the DXCC list (country name, prefix, coordinates and zones).
    /// </summary>
    public class DXCCData
    {
        public string Name;
        public string Prefix;
        public string Atlas;
        public string CQ;
        public string ITU;
        public string Cont;
        public double Lat;
        public double Lon;
        public string UTC;
    }
}
