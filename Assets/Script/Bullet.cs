using UnityEngine;

public class Bullet : MonoBehaviour
{
    private void OnTriggerEnter2D(Collider2D collision)
    {
        // 1. Nếu chạm vào Tường (đảm bảo các bức tường có Tag là "Wall")
        if (collision.CompareTag("Wall"))
        {
            Destroy(gameObject);
        }

        // 2. Nếu chạm vào BotAgent (Boss)
        if (collision.CompareTag("Agent"))
        {
            DodgeAgent agent = collision.GetComponent<DodgeAgent>();
            if (agent != null)
            {
                // Phạt điểm âm vì bị dính đạn (phạt vừa phải vì né là phụ)
                agent.ApplyBulletPenalty(); 
            }
            
            // Hủy viên đạn ngay lập tức, không cho bay xuyên qua Boss
            Destroy(gameObject);
        }
    }
}