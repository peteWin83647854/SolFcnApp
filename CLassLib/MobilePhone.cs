using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using System.Threading.Tasks;

namespace MyClassLib
{

    //public class MobilePhone
    //{
    //    //public TelephoneData TelephoneData { get; set; }    
    //    //public MobilePhone(TelephoneData _telData)
    //    //{
    //    //    this.TelephoneData = _telData;
    //    //}
    //    public string Name { get; set; }

    //}
    //public class TelephoneData(int hardDiskSizeBytes)
    //{
    //    public int Year { get; set; }
    //    public decimal Price { get; set; }
    //    public string GPUModel { get; set; }
    //    public int HardDiskSizeBytes { get; set; }
    //    public float HardDiskSizeGB
    //    {
    //        get
    //        {

    //            return (HardDiskSizeBytes / 1024f) / 1024f;
    //        }
    //    }
    //    public float HardDiskSizeMB
    //    {
    //        get
    //        {
    //            return (HardDiskSizeBytes / 1024f) / 1024f;
    //        }
    //    }
    //}

    public class MobilePhoneData
    {
        public int year { get; set; }
        public double price { get; set; }

        [JsonProperty("CPU model")]
        public string CPUmodel { get; set; }

        [JsonProperty("Hard disk size")]
        public string Harddisksize { get; set; }
        public string color { get; set; }
    }

    public class MobilePhone
    {
        public string name { get; set; }
        public MobilePhoneData data { get; set; }
    }
}
